# 配置表（Luban）

本项目使用 [Luban](https://www.datable.cn) 生成配置表代码与数据：

- 数据源：`DataTables/Datas/*.xlsx`（**唯一可编辑的数据源**）
- 生成代码：`Assets/Config/Gen/`（`cs-bin`，命名空间 `GameConfig`）
- 生成数据：`Assets/Config/Data/*.bytes`（`bin`）
- 运行时入口：`Assets/Config/Runtime/ConfigModule.cs`
- 工具：`Tools/Luban/`（v5.2.0，随仓库提交）
- 运行时包：`LocalPackages/Luban`（luban_unity 子模块）

## 快速开始

```powershell
# 生成代码 + 数据
powershell -NoProfile -ExecutionPolicy Bypass -File DataTables/gen.ps1

# 只校验，不写文件
powershell -NoProfile -ExecutionPolicy Bypass -File DataTables/gen.ps1 -Validate
```

编辑器内也可以用菜单：`Tools/Config/生成配置表`、`Tools/Config/仅校验`。

## 新增一张表

以 `item.TbItem` 为例：

1. 新建 `DataTables/Datas/xxx.xlsx`，按下面的行结构写字段定义和数据：

   | 行 | 内容 |
   | --- | --- |
   | `##var` | 字段名 |
   | `##type` | `int` / `string` / `bool` / `float` / `long` / 自定义 bean |
   | `##group` | 字段分组（本项目的表统一用 `c`） |
   | `##` | 中文注释 |
   | 数据行 | 第一列留空 |

2. 在 `DataTables/Datas/__tables__.xlsx` 追加一行注册：

   | full_name | value_type | read_schema_from_file | input | index | mode | group | comment |
   | --- | --- | --- | --- | --- | --- | --- | --- |
   | `item.TbItem` | `item.Item` | `true` | `item.xlsx` | `id` | `map` | `c` | 道具表示例 |

   - `read_schema_from_file=true` 时，字段定义只写在数据表表头，**不要**再在 `__beans__.xlsx` 里重复定义 `item.Item`。
   - `index` 是 map 表的主键字段；`mode` 可选 `map`、`list`、`one`。
   - 新增的自定义结构体/枚举写进 `__beans__.xlsx` / `__enums__.xlsx`，同样以 `##var` 行开头。

3. 重新导表。生成代码里会出现 `GameConfig.xxx.TbYyy`，数据文件名是表全名小写、点换下划线，例如 `item_tbitem.bytes`。

## 运行时加载

`ConfigModule.InitializeAsync(ResourcePackage package)` 会：

1. 通过 `package.GetAssetInfos(ConfigModule.AssetTag)` 取出所有 `config` 标签的资源；
2. 逐个 `LoadAssetAsync<TextAsset>(address)`，把 `.bytes` 读成 `byte[]`；
3. 调用 `ConfigModule.BuildTables` 构造 `Tables`。

`loader` 的 key 与数据文件名（去扩展名）一致，例如 `item_tbitem`，因此 YooAsset 地址规则必须保持 `AddressByFileName`。

```csharp
var config = ModuleRepository.GetOrCreate<ConfigModule>();
await config.InitializeAsync(package);
var item = config.Tables.TbItem.Get(1001);
```

> 目前项目还没有正式启动流程，`ConfigModule` 只提供 API，未在场景中接线。

## YooAsset 收集配置

`Assets/BundleCollectorSetting.asset` 中的 `Config` 分组：

- 收集路径：`Assets/Config/Data`
- 地址规则：`AddressByFileName`（包级 `SupportExtensionless` 已开启，地址为 `item_tbitem`）
- 打包规则：`PackDirectory`
- 过滤规则：`CollectAll`
- **分组级** `AssetTags: config`

标签必须配在分组上；配在 collector 上不会出现在 `GetAssetInfos("config")` 的结果里。

## 版本与升级

- 工具版本记录在 `Tools/Luban/version.txt`。
- `LocalPackages/Luban` 固定 commit，见 `.gitmodules` 与子模块 HEAD。
- 升级 Luban 时必须同批提交：`Tools/Luban`、`LocalPackages/Luban`、`Assets/Config/Gen`、`Assets/Config/Data`。bin 格式与工具版本绑定，只升级一部分会读不出数据。

## 常见问题

| 现象 | 排查 |
| --- | --- |
| `未找到 dotnet` | 安装 .NET SDK 8.0+，`dotnet --version` 可用 |
| `未找到 Luban 工具` | 确认 `Tools/Luban/Luban.dll` 已提交 |
| 校验失败并指向某行 | 按 Luban 报错修 Excel；`--strict` 会把校验失败当成错误 |
| `未生成任何数据文件` | 检查 `luban.conf` 的 `groups`/`targets`/`dataDir`，以及 `__tables__.xlsx` 是否有数据行 |
| 运行时 `配置资源为空` | 检查 `BundleCollectorSetting.asset` 的 Config 分组是否存在、`AssetTags` 是否为 `config`、是否已构建 Bundle |
| 运行时 `配置数据缺失: xxx` | 检查表是否重新导出、`Assets/Config/Data` 是否包含对应 `.bytes` |
| 表改名/删表后残留旧文件 | Luban 不会删除旧生成物，手动删除 `Assets/Config/Gen`、`Assets/Config/Data` 中对应的旧文件后重新生成（保留 `.meta` 可避免 GUID 变化） |
