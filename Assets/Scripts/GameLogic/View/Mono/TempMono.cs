using System;
using Cysharp.Threading.Tasks;
using GameLogic.Launch;
using UnityEngine;

public class TempMono : MonoBehaviour
{
    private const string AssetAddress = "CFXR Electrified 3";

    private bool _ready;

    private void Start()
    {
        if (!AssetService.IsReady)
        {
            Debug.LogWarning("[TempMono] 资源包未就绪：请从 Boot 场景进入；直接打开占位场景不会初始化资源。");
            return;
        }

        _ready = true;
        Debug.Log("[TempMono] 资源包已就绪，点击鼠标左键生成特效。");
    }

    private void Update()
    {
        if (_ready && Input.GetMouseButtonDown(0))
        {
            ShowVfx().Forget();
        }
    }

    private async UniTaskVoid ShowVfx()
    {
        try
        {
            var handle = AssetService.LoadAssetAsync<GameObject>(AssetAddress);
            await handle;

            var prefab = handle.AssetObject as GameObject;
            if (prefab == null)
            {
                Debug.LogError($"[TempMono] 资源加载失败：{AssetAddress}");
                handle.Release();
                return;
            }

            var instance = Instantiate(prefab, transform.position, Quaternion.identity);
            await UniTask.WaitForSeconds(2f);
            Destroy(instance);
            handle.Release();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }
}
