# Luban 配置表接入设计（生产管线）

## 目标

以 Excel 为唯一数据源，用固定版本的 Luban 生成 C# 代码和 bin 数据，运行时通过 YooAsset 加载，编辑器内一键导表，并保证“生成代码 + 生成数据 + 工具版本”一起提交、可以互相校验。

具体目标：

1. 新增配置源工程，业务表只写 Excel。
2. 工具随仓库提交，新人和 CI 不需要额外安装 Luban。
3. 生成物落到固定目录，YooAsset 以固定地址规则收集。
4. 运行时提供 `ConfigModule`，从 YooAsset 包中枚举并加载全部配置数据。
5. 编辑器菜单一键生成/校验，失败即报错，不产生半成品。
6. EditMode 测试能在不启动游戏的情况下读盘构造 `Tables`，抓出代码与数据不一致。

## 非目标

- 不修改 `Assets/Scripts/GameLogic/View/Mono/TempMono.cs`，也不新增启动流程；`ConfigModule` 只提供 API，接线留给后续正式启动流程。
- 不做 l10n 多语言、json/bin 双格式、服务端 target、自定义异步模板。
- 不做热重载、按需加载、差分更新。
- 不做 CI 配置；只保证 `gen.ps1` 可以在 Unity 外被 CI 直接调用。
- 不自动执行任何 `git add` / `git commit` / `git push`。

## 关键决策

| 决策点 | 选择 | 理由 |
| --- | --- | --- |
| 运行时数据格式 | 仅 bin（`-c cs-bin -d bin`） | 用户已确认；体积小、解析快；代价是格式与工具版本绑定，靠锁版本 + 同批提交解决 |
| 数据源 | Excel `.xlsx` | 用户已确认；策划可直接编辑 |
| 生成代码命名空间 | `GameConfig`（`topModule`） | 与程序集同名，业务侧写 `GameConfig.Tables`、`GameConfig.item.TbItem` 语义清晰；改回 `cfg` 只需改一行配置 |
| Luban 工具 | 提交 v5.2.0 Release 到 `Tools/Luban/` | 工具约 1.6MB，入库成本低，版本可追溯 |
| Luban 运行时包 | `LocalPackages/Luban` 子模块，`manifest.json` 用 `file:` 引用 | 与 YooAsset、UniTask 的现有管理方式一致；子模块天然锁定 commit |
| 示例表 | `item.TbItem`，map 表，3 行数据 | 足够验证代码生成、数据导出、加载、测试全链路 |
| 运行时报文 | 全部使用 `InvalidOperationException`/`Debug.LogError`，异常信息带表名/资源地址 | 缺表、漏配 tag 时能直接定位 |

## 目录与文件清单

```
Unity-Mini/
├─ DataTables/                          # 配置源工程（不在 Assets 下）
│  ├─ luban.conf
│  ├─ Defines/
│  │  └─ builtin.xml                    # 从 Luban MiniTemplate 复制，随工具版本
│  ├─ Datas/
│  │  ├─ __tables__.xlsx                # 表清单（显式注册）
│  │  ├─ __beans__.xlsx                 # 只保留表头，本期无自定义 bean
│  │  ├─ __enums__.xlsx                 # 只保留表头，本期无枚举
│  │  └─ item.xlsx                      # 示例数据表，自带 ##var/##type
│  ├─ gen.ps1                           # 唯一导表入口（Windows PowerShell 5.1 兼容）
│  └─ README.md                         # 加表、导表、排错说明
├─ Tools/
│  └─ Luban/                            # v5.2.0 Release 解压后提交
│     ├─ Luban.dll 及其依赖
│     └─ version.txt                    # 记录 5.2.0、来源 URL、内置 Luban.Runtime 版本
├─ LocalPackages/
│  └─ Luban/                            # luban_unity 子模块（固定 commit）
├─ Assets/
│  ├─ Config/
│  │  ├─ GameConfig.asmdef              # 名称 GameConfig
│  │  ├─ Gen/                           # Luban 生成代码，禁止手改
│  │  │  ├─ Tables.cs
│  │  │  └─ item/
│  │  │     ├─ TbItem.cs
│  │  │     └─ Item.cs
│  │  ├─ Runtime/
│  │  │  └─ ConfigModule.cs             # 手写运行时入口
│  │  └─ Data/                          # Luban 生成数据，YooAsset 收集
│  │     └─ item_tbitem.bytes
│  ├─ Editor/
│  │  └─ ConfigGeneratorMenu.cs         # Tools/Config/* 菜单
│  └─ Tests/
│     └─ GameConfig/
│        ├─ GameConfig.Tests.asmdef
│        └─ ConfigTableTests.cs
└─ docs/superpowers/specs/2026-12-13-luban-config-design.md
```

约定：

- `Assets/Config/Gen/` 和 `Assets/Config/Data/` 由 Luban 整体接管，每次生成会先清空，不能放任何手写文件。
- 生成代码文件头自带 `auto-generated` 警告，README 中再次声明禁止手改。
- `DataTables/Datas/*.xlsx` 是唯一数据源，`Assets/Config/Data/*.bytes` 是派生产物，两者必须一起提交。

## 依赖引入

### 1. Luban 运行时（`LocalPackages/Luban`）

- 仓库：`https://github.com/focus-creative-games/luban_unity.git`
- 固定 commit：`061314200e2f03307c4d90b448e1de7b85431905`（package 版本 `1.2.0`，`package.json` 位于仓库根目录）
- 该包提供 `Runtime/Luban.Runtime.asmdef`（程序集名 `Luban.Runtime`，`autoReferenced: true`，`allowUnsafeCode: true`）以及 `Luban.ByteBuf`、`Luban.BeanBase`。

`Packages/manifest.json` 增加：

```json
"com.code-philosophy.luban": "file:../LocalPackages/Luban"
```

`LocalPackages/Luban` 落地后，`.gitmodules` 追加：

```ini
[submodule "LocalPackages/Luban"]
	path = LocalPackages/Luban
	url = https://github.com/focus-creative-games/luban_unity.git
```

> 由于项目规则禁止自动暂存，实施时只做 `git clone` + `checkout` 固定 commit + 写 `.gitmodules`，不执行 `git add`。交付说明中列出用户需要执行的 `git add .gitmodules LocalPackages/Luban`，把该目录登记为子模块。

### 2. 工具本体（`Tools/Luban`）

- 从 `https://github.com/focus-creative-games/luban/releases/tag/v5.2.0` 下载 `Luban.7z`（1.61MB）解压。
- 本机没有 7z 命令，使用 Windows 自带的 `tar.exe`（bsdtar，支持 7z）解压；若失败则下载官方 `7zr.exe` 处理，不引入其他依赖。
- `version.txt` 内容至少包含：`5.2.0`、Release URL、压缩包 SHA256、解压日期，便于复现。

## 表定义

### `__tables__.xlsx`

5.x 使用 `##var` 行描述列，数据行首列为空。示例文件包含表头行、说明行，以及一条示例表注册：

| 列 | 值 |
| --- | --- |
| full_name | `item.TbItem` |
| value_type | `item.Item` |
| read_schema_from_file | `true` |
| input | `item.xlsx` |
| index | `id` |
| mode | `map` |
| group | `c` |
| comment | 道具表示例 |

说明：`read_schema_from_file=true` 时字段定义来自 `item.xlsx` 的 `##var`/`##type`，**不能**在 `__beans__.xlsx` 里重复定义 `item.Item`，否则会报重复定义。

### `item.xlsx`

四行结构：

| 行 | 内容 |
| --- | --- |
| `##var` | `id`、`name`、`quality`、`desc` |
| `##type` | `int`、`string`、`int`、`string` |
| `##group` | `c`、`c`、`c`、`c` |
| `##` | 中文注释 |
| 数据行 | 3 行示例数据，主键分别为 1001、1002、1003 |

### `__beans__.xlsx` / `__enums__.xlsx`

本期没有自定义结构体和枚举，只保留 5.x 要求的 `##var` 表头行与说明行，不写数据行；保留文件是为了后续加表时不用改 `luban.conf`。

### `luban.conf`

```json
{
  "groups": [{ "names": ["c"], "default": true }],
  "schemaFiles": [
    { "fileName": "Defines", "type": "" },
    { "fileName": "Datas/__tables__.xlsx", "type": "table" },
    { "fileName": "Datas/__beans__.xlsx", "type": "bean" },
    { "fileName": "Datas/__enums__.xlsx", "type": "enum" }
  ],
  "dataDir": "Datas",
  "targets": [
    { "name": "client", "manager": "Tables", "groups": ["c"], "topModule": "GameConfig" }
  ],
  "xargs": []
}
```

## 导表脚本 `DataTables/gen.ps1`

### 接口

```powershell
# 生成代码 + 数据
powershell -NoProfile -ExecutionPolicy Bypass -File DataTables/gen.ps1

# 只校验，不写任何文件
powershell -NoProfile -ExecutionPolicy Bypass -File DataTables/gen.ps1 -Validate
```

### 行为

1. `$ErrorActionPreference = 'Stop'`，设置控制台 UTF-8，保证中文报错可读。
2. 以 `$PSScriptRoot` 推出仓库根目录，校验：
   - `dotnet` 存在（`Get-Command dotnet`），否则提示安装 .NET SDK 8.0+；
   - `Tools/Luban/Luban.dll` 存在，否则提示工具未入库。
3. 参数数组统一构造（避免引号拼接问题），通过 `& dotnet @lubanArgs` 调用。核心参数：

```
-t client
-c cs-bin
-d bin
--conf <root>/DataTables/luban.conf
-x outputCodeDir=<root>/Assets/Config/Gen
-x outputDataDir=<root>/Assets/Config/Data
--strict
--locale zh
```

4. `-Validate` 模式不传 `-c`/`-d`，改为追加 `-f`：Luban 在无 code/data target 时仍会强制加载数据并执行完整 schema 与数据校验，不写任何文件。
5. 编码约定（实施时踩过坑）：Luban（.NET）重定向输出是 UTF-8，脚本需 `[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)`；同时脚本自身必须以 **UTF-8 with BOM** 保存（Windows PowerShell 5.1 否则按 ANSI 解析中文并报语法错误），脚本会额外把完整日志以 UTF-8 写入 `Temp/luban_last.log`，Unity 菜单优先读取该文件。
6. 捕获 stdout/stderr，`$LASTEXITCODE -ne 0` 时打印日志尾部并 `exit 1`；成功时打印生成的表数量与输出目录。
7. 不清理源码目录，不执行 git 操作。

### 失败处理

| 场景 | 行为 |
| --- | --- |
| 未安装 .NET SDK | 脚本报错并给出下载地址，退出码 1 |
| `Tools/Luban/Luban.dll` 缺失 | 报错指出期望路径，退出码 1 |
| Excel 类型/主键/引用校验失败 | Luban 非零退出，脚本原样回显错误，退出码 1 |
| 输出目录为空 | 视为失败（防止 target/group 配错导致“成功但没生成”） |
| 生成成功 | 退出码 0，Unity 菜单随后 `AssetDatabase.Refresh()` |

## 运行时 `ConfigModule`

### 程序集

`Assets/Config/GameConfig.asmdef`：

```json
{
  "name": "GameConfig",
  "rootNamespace": "GameConfig",
  "references": ["BaseFramework", "Luban.Runtime", "UniTask", "YooAsset"],
  "includePlatforms": [],
  "allowUnsafeCode": false,
  "autoReferenced": true
}
```

说明：

- 生成代码和手写模块放在同一个程序集，测试程序集可以直接引用它。
- 引用名使用现有项目的 asmdef 名称，避免 GUID 引用在文件搬迁后失效。
- `IModule` 来自 `BaseFramework.Module`（`Assets/Scripts/BaseFramework/Module/IModule.cs`）。

### 公开 API

```csharp
namespace GameConfig
{
    public sealed class ConfigModule : IModule
    {
        public const string AssetTag = "config";

        public bool IsLoaded { get; }
        public Tables Tables { get; }                 // 未加载时抛 InvalidOperationException
        public UniTask InitializeAsync(ResourcePackage package);
        public static Tables BuildTables(IReadOnlyDictionary<string, byte[]> files);
        public void Dispose();
    }
}
```

### `BuildTables`

纯函数，便于测试：

```csharp
public static Tables BuildTables(IReadOnlyDictionary<string, byte[]> files)
{
    return new Tables(key =>
    {
        if (files.TryGetValue(key, out var bytes) == false)
            throw new InvalidOperationException($"配置数据缺失: {key}");
        return new ByteBuf(bytes);
    });
}
```

`loader` 的 key 与 Luban 生成代码一致（表全名小写、点变下划线），也与 `.bytes` 文件名一致（如 `item_tbitem`），因此不需要额外映射表。

### `InitializeAsync(ResourcePackage package)`

1. 已加载则直接返回，保证幂等。
2. `package.GetAssetInfos(AssetTag)` 取得全部配置资源；为空时抛出：
   `InvalidOperationException("配置资源为空，请检查 YooAsset 收集器的 AssetTags 是否包含 config")`。
3. 对每个 `AssetInfo` 调 `package.LoadAssetAsync<TextAsset>(info.Address)`，**顺序** await 每个 handle（不用 `UniTask.WhenAll`：失败时能确定已加载的 handle 集合并逐个 `Release`，避免“部分成功无法清理”与并行加载在低端设备上的额外峰值）；任一失败则释放已加载的 handle 后抛出，异常包含资源地址和 `handle.Error`。
4. 把 `(handle.GetAssetInfo().Address, ((TextAsset)handle.AssetObject).bytes)` 写入 `Dictionary<string, byte[]>`，handle 存入内部列表。
5. `Tables = BuildTables(dictionary)`。
6. 全程只在 Unity 主线程调用；`InitializeAsync` 不做并发去重（调用方保证只调一次）。

### `Dispose`

- 逐个 `handle.Release()`，清空 handle 列表与字节字典，`Tables = null`。
- 模块由 `ModuleRepository.Shutdown()` 统一释放；`Release` 失败不抛出，记录日志。

### 使用方式（留给后续启动流程）

```csharp
var config = ModuleRepository.GetOrCreate<ConfigModule>();
await config.InitializeAsync(package);
var item = config.Tables.TbItem.Get(1001);
```

本期不做接线，因此这段代码只写进 README/注释，不落到场景或 `TempMono`。

## YooAsset 收集配置

修改 `Assets/BundleCollectorSetting.asset`，在 `DefaultPackage` 下新增分组：

```yaml
- GroupName: Config
  GroupDesc: 配置表 bin 数据
  AssetTags: config
  ActiveRuleName: EnableGroup
  Collectors:
  - CollectPath: Assets/Config/Data
    CollectorGUID:
    CollectorType: 0
    AddressRuleName: AddressByFileName
    PackRuleName: PackDirectory
    FilterRuleName: CollectAll
    AssetTags:
    UserData:
```

- 地址规则 `AddressByFileName` + `SupportExtensionless: 1`（现有设置）→ `item_tbitem.bytes` 的地址为 `item_tbitem`，与 loader key 对齐。
- 标签放在**分组**上（`BundleCollectorGroup.AssetTags`），`GetAssetInfos("config")` 才能按标签枚举。
- `CollectorGUID` 留空：该字段用于收集路径变更追踪，为空不会影响构建；Unity 首次打开收集器窗口后会自动补全。
- 3.0-beta 没有 RawFile 收集器，`.bytes` 按 TextAsset 导入，运行时用 `LoadAssetAsync<TextAsset>` 读取 `bytes`，不要尝试 `LoadRawFileAsync`。

## 编辑器菜单

`Assets/Editor/ConfigGeneratorMenu.cs`：

- `Tools/Config/生成配置表`：调用 `gen.ps1`。
- `Tools/Config/仅校验`：调用 `gen.ps1 -Validate`。

实现约束：

- 用 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<repo>/DataTables/gen.ps1"`，工作目录设为仓库根目录；不依赖 pwsh 7。
- `RedirectStandardOutput/Error = true`、`UseShellExecute = false`、`CreateNoWindow = true`；用 `ReadToEndAsync()` 同时读取两个流，避免缓冲区死锁。
- 同步等待期间显示 `EditorUtility.DisplayProgressBar`；退出码非 0 时用 `EditorUtility.DisplayDialog` 显示日志尾部（约 2000 字符），同时 `Debug.LogError` 完整日志。
- 成功后 `AssetDatabase.Refresh()`，并在 Console 打印生成的表数量和 `Assets/Config/Data` 路径。

## 测试

### asmdef

`Assets/Tests/GameConfig/GameConfig.Tests.asmdef`：

```json
{
  "name": "GameConfig.Tests",
  "rootNamespace": "GameConfig.Tests",
  "references": ["GameConfig", "Luban.Runtime", "UniTask", "UnityEngine.TestRunner", "UnityEditor.TestRunner"],
  "includePlatforms": ["Editor"],
  "overrideReferences": true,
  "precompiledReferences": ["nunit.framework.dll"],
  "autoReferenced": false,
  "defineConstraints": ["UNITY_INCLUDE_TESTS"]
}
```

### `ConfigTableTests`

1. `LoadGeneratedTables_CanReadAllData`：
   - 枚举 `Path.Combine(Application.dataPath, "Config/Data")` 下所有 `*.bytes`；
   - key 取文件名去掉扩展名，value 取 `File.ReadAllBytes`；
   - `ConfigModule.BuildTables(files)`；
   - 断言 `Tables.TbItem.Get(1001)` 非空、`Name`/`Quality` 与 Excel 一致，`DataList.Count == 3`。
2. `BuildTables_MissingKey_Throws`：传入空字典，断言 `InvalidOperationException` 且消息包含缺失的 key。
3. 测试只覆盖“读盘 → 构造 Tables”，不启动 YooAsset；YooAsset 实际加载由后续启动流程接线后手动验证。

## 版本管理与升级

提交范围（一次性）：

- `DataTables/`：`luban.conf`、`Defines/builtin.xml`、`Datas/*.xlsx`、`gen.ps1`、`README.md`
- `Tools/Luban/`：Release 解压产物 + `version.txt`
- `LocalPackages/Luban`：子模块 gitlink + `.gitmodules` 条目
- `Packages/manifest.json`
- `Assets/Config/`：`GameConfig.asmdef`、`Gen/`、`Runtime/ConfigModule.cs`、`Data/`
- `Assets/Editor/ConfigGeneratorMenu.cs`
- `Assets/Tests/GameConfig/`
- `Assets/BundleCollectorSetting.asset`
- 本文档

升级 Luban 的流程（写进 README）：

1. 替换 `Tools/Luban`，更新 `version.txt`。
2. 升级 `LocalPackages/Luban` 子模块到与工具匹配的 commit。
3. 重新执行 `gen.ps1`，提交 `Gen/` 与 `Data/` 的全部变化。
4. 三者必须在同一个提交里，否则会出现“代码按新格式读、数据按旧格式写”的问题。

## 风险与取舍

1. **bin 格式与工具版本绑定**：Luban 5.x 的 bin 格式偶有调整；已通过固定工具版本 + 同批提交缓解，升级时必须重导全部数据。
2. **生成目录被清空**：`outputCodeDir` / `outputDataDir` 每次生成前清理，任何手写文件都会被删除；目录命名和 README 都要强调这一点。
3. **全量加载常驻内存**：本期一次性加载所有表，表量级变大后需要改按需加载（另开设计）。
4. **没有运行时接线**：`ConfigModule` 暂无调用方，只能验证编译与 EditMode 测试；YooAsset 的 tag/地址链路需要等正式启动流程接入后验证，设计里已给出明确异常便于排查。
5. **漏配收集器标签**：`GetAssetInfos` 返回空会直接报错；如果误把标签配在 collector 而不是 group 上，同样会报这个错，README 中给出检查清单。
6. **Excel 二进制不利于 code review**：结构和注释以 `__tables__.xlsx` 为准；重要字段变更应在 PR 描述里说明。

## 验收标准

1. 全新克隆 + 执行 `powershell -NoProfile -ExecutionPolicy Bypass -File DataTables/gen.ps1`，退出码 0，且生成：
   - `Assets/Config/Gen/Tables.cs`
   - `Assets/Config/Gen/item/TbItem.cs`
   - `Assets/Config/Gen/item/Item.cs`
   - `Assets/Config/Data/item_tbitem.bytes`
2. 故意把 `item.xlsx` 两行主键改成相同值再执行脚本，退出码非 0，错误信息包含主键冲突/校验失败，且不产生新的生成物。
3. Unity 编译无错误、无警告新增；`GameConfig.Tests` 在 Test Runner 中全绿。
4. `Assets/BundleCollectorSetting.asset` 中出现 `Config` 分组，`AssetTags=config`，收集路径为 `Assets/Config/Data`；构建 Bundle 后报告里包含 `item_tbitem`，标签为 `config`。
5. `Tools/Config/生成配置表` 与 `Tools/Config/仅校验` 在编辑器中可用，失败时弹窗显示 Luban 原始错误。
6. `TempMono.cs` 与场景文件无改动。
