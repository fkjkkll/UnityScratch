using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic.Launch
{
    /// <summary>占位场景的展示脚本：显示最近一次启动的包版本、配置行数与耗时。</summary>
    public sealed class PlaceholderView : MonoBehaviour
    {
        [SerializeField] private Text _label;

        private IEnumerator Start()
        {
            // 等一帧，确保 GameBootstrap 在场景加载完成后写入最终耗时。
            yield return null;

            string text;
            if (BootReport.HasValue)
            {
                text = $"启动完成\n包版本: {BootReport.PackageVersion}\nTbItem: {BootReport.TbItemCount} 行\n总耗时: {BootReport.ElapsedMs} ms";
            }
            else
            {
                text = "启动完成（直接打开该场景，未经过 Boot）";
            }

            if (_label != null)
            {
                _label.text = text;
            }
            Debug.Log($"[Boot] placeholder ready; {text.Replace('\n', ' ')}");
        }
    }
}
