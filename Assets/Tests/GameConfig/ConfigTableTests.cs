using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace GameConfig.Tests
{
    /// <summary>
    /// 直接读取 Assets/Config/Data 下的 bin 数据构造 Tables，不依赖 YooAsset 运行环境。
    /// 目的是在 EditMode 下抓出“生成的代码与生成的数据不一致”或“生成物没提交”的问题。
    /// </summary>
    public sealed class ConfigTableTests
    {
        private static Dictionary<string, byte[]> LoadGeneratedFiles()
        {
            var dataDir = Path.Combine(Application.dataPath, "Config", "Data");
            Assert.IsTrue(Directory.Exists(dataDir), $"配置数据目录不存在: {dataDir}，请先执行 DataTables/gen.ps1");

            var files = new Dictionary<string, byte[]>();
            foreach (var path in Directory.GetFiles(dataDir, "*.bytes"))
            {
                files[Path.GetFileNameWithoutExtension(path)] = File.ReadAllBytes(path);
            }

            return files;
        }

        [Test]
        public void LoadGeneratedTables_CanReadAllData()
        {
            var tables = ConfigModule.BuildTables(LoadGeneratedFiles());

            Assert.IsNotNull(tables.TbItem, "未找到 TbItem，检查 __tables__.xlsx 是否注册了 item.TbItem");
            Assert.AreEqual(3, tables.TbItem.DataList.Count);

            var item = tables.TbItem.Get(1001);
            Assert.AreEqual("新手剑", item.Name);
            Assert.AreEqual(1, item.Quality);
            Assert.AreEqual("冒险开始时的初始武器", item.Desc);
        }

        [Test]
        public void BuildTables_MissingKey_Throws()
        {
            var exception = Assert.Throws<System.InvalidOperationException>(
                () => ConfigModule.BuildTables(new Dictionary<string, byte[]>()));

            StringAssert.Contains("item_tbitem", exception.Message);
        }
    }
}
