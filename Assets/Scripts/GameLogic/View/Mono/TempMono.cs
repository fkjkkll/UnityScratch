using Cysharp.Threading.Tasks;
using UnityEngine;
using YooAsset;

public class TempMono : MonoBehaviour
{
    private const string PackageName = "DefaultPackage";
    private const string AssetAddress = "CFXR Electrified 3";

    private ResourcePackage _package;
    private AssetHandle _handler;
    private GameObject _gameObject;
    private bool _packageInitialized;
    
    private void Start()
    {
        InitializePackage().Forget();
    }

    /// <summary>
    /// 仅用于测试加载
    /// </summary>
    private async UniTask InitializePackage()
    {
        if (YooAssets.IsInitialized == false)
            YooAssets.Initialize();

        if (YooAssets.TryGetPackage(PackageName, out _package) == false)
            _package = YooAssets.CreatePackage(PackageName);

        if (_package.InitializeStatus != EOperationStatus.Succeeded)
        {
            // The package must be initialized from the built-in files before any asset can be loaded.
            var options = new OfflinePlayModeOptions
            {
                BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters()
            };
            var initializeOperation = _package.InitializePackageAsync(options);
            await initializeOperation;

            if (initializeOperation.Status != EOperationStatus.Succeeded)
            {
                Debug.LogError($"Failed to initialize YooAsset package '{PackageName}': {initializeOperation.Error}");
                _package = null;
                return;
            }
        }

        // Offline mode initializes the file system first. The active manifest must be loaded separately.
        var versionOperation = _package.RequestPackageVersionAsync();
        await versionOperation;
        if (versionOperation.Status != EOperationStatus.Succeeded)
        {
            Debug.LogError($"Failed to request YooAsset package version for '{PackageName}': {versionOperation.Error}");
            _package = null;
            return;
        }

        var manifestOptions = new LoadPackageManifestOptions(versionOperation.PackageVersion, 60);
        var manifestOperation = _package.LoadPackageManifestAsync(manifestOptions);
        await manifestOperation;
        if (manifestOperation.Status != EOperationStatus.Succeeded)
        {
            Debug.LogError($"Failed to load YooAsset package manifest for '{PackageName}': {manifestOperation.Error}");
            _package = null;
            return;
        }

        _packageInitialized = true;
    }

    void Update()
    {
        if (Input.GetMouseButtonDown(0))
        {
            ShowVfx().Forget();
        }
    }

    private async UniTask ShowVfx()
    {
        if (_packageInitialized == false)
            return;

        if (_handler == null)
        {
            _handler = _package.LoadAssetAsync<GameObject>(AssetAddress);
            await _handler.ToUniTask();
            if (!_handler.IsValid)
                return;
            var prefab = _handler.GetAssetObject<GameObject>();
            _gameObject = GameObject.Instantiate(prefab);
        }

        if (_gameObject == null)
            return;
        _gameObject.SetActive(false);
        await UniTask.NextFrame();
        _gameObject.SetActive(true);
    }
}
