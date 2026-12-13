using System;
using System.Diagnostics;
using System.Threading;
using BaseFramework.Module;
using Cysharp.Threading.Tasks;
using GameConfig;
using GameLogic.Logic.ModuleDriver;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace GameLogic.Launch
{
    /// <summary>
    /// 启动唯一入口：初始化资源包 -> 加载配置表 -> 注册模块并创建常驻驱动 -> 加载占位场景。
    /// 失败时停留在 Boot 界面并可重试；重试依赖各阶段的幂等性。
    /// </summary>
    public sealed class GameBootstrap : MonoBehaviour
    {
        private const string PlaceholderSceneName = "Placeholder";

        [SerializeField] private Text _phaseText;
        [SerializeField] private Image _progressFill;
        [SerializeField] private Text _errorText;
        [SerializeField] private Button _retryButton;

        private ConfigModule _config;
        private CancellationTokenSource _cts;
        private BootPhase _currentPhase;
        private bool _sceneLoaded;
        private bool _running;

        private void Awake()
        {
            _cts = new CancellationTokenSource();
            if (_retryButton != null)
            {
                _retryButton.gameObject.SetActive(false);
                _retryButton.onClick.AddListener(OnRetryClicked);
            }
            if (_errorText != null)
            {
                _errorText.text = string.Empty;
            }
        }

        private void Start()
        {
            RunAsync().Forget();
        }

        private void OnDestroy()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
        }

        private void OnRetryClicked()
        {
            if (_running)
            {
                return;
            }
            RunAsync().Forget();
        }

        private async UniTaskVoid RunAsync()
        {
            if (_running)
            {
                return;
            }

            _running = true;
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await RunCoreAsync(stopwatch);
            }
            catch (OperationCanceledException)
            {
                Debug.Log("[Boot] cancelled");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                ShowError(exception);
            }
            finally
            {
                _running = false;
            }
        }

        private async UniTask RunCoreAsync(Stopwatch stopwatch)
        {
            SetPhase(BootPhase.InitializingAssets, 0.05f);
            await AssetService.InitializeAsync(
                AssetService.DefaultPackageName,
                new Progress<float>(value => SetProgress(0.05f + 0.30f * value)));
            Debug.Log($"[Boot] assets initialized in {stopwatch.ElapsedMilliseconds}ms (version={AssetService.PackageVersion})");

            SetPhase(BootPhase.LoadingConfig, 0.40f);
            if (_config == null)
            {
                _config = new ConfigModule();
            }
            if (!_config.IsLoaded)
            {
                await _config.InitializeAsync(AssetService.Package, (loaded, total) =>
                {
                    float ratio = total > 0 ? (float)loaded / total : 0f;
                    SetProgress(0.40f + 0.30f * ratio);
                    SetPhaseText($"加载配置表 ({loaded}/{total})");
                });
            }
            Debug.Log($"[Boot] config loaded, TbItem={_config.Tables.TbItem.DataList.Count}");
            _cts.Token.ThrowIfCancellationRequested();

            SetPhase(BootPhase.CreatingModules, 0.75f);
            if (!ModuleRepository.TryGet<ConfigModule>(out _))
            {
                ModuleRepository.Register(_config);
            }
            EnsureModuleDriver();
            _cts.Token.ThrowIfCancellationRequested();

            SetPhase(BootPhase.LoadingScene, 0.85f);
            BootReport.Set(AssetService.PackageVersion, _config.Tables.TbItem.DataList.Count, stopwatch.ElapsedMilliseconds);
            if (!_sceneLoaded)
            {
                var operation = SceneManager.LoadSceneAsync(PlaceholderSceneName, LoadSceneMode.Single);
                if (operation == null)
                {
                    throw new InvalidOperationException($"无法加载场景 {PlaceholderSceneName}，请确认已加入 Build Settings。");
                }
                await operation;
                _sceneLoaded = true;
            }

            BootReport.Set(AssetService.PackageVersion, _config.Tables.TbItem.DataList.Count, stopwatch.ElapsedMilliseconds);
            Debug.Log($"[Boot] scene '{PlaceholderSceneName}' loaded, total {stopwatch.ElapsedMilliseconds}ms");
        }

        private static void EnsureModuleDriver()
        {
            var driverObject = new GameObject("[ModuleRepository]");
            driverObject.AddComponent<ModuleRepositoryDriver>();
        }

        private void SetPhase(BootPhase phase, float progress)
        {
            _currentPhase = phase;
            SetPhaseText(PhaseName(phase));
            SetProgress(progress);
        }

        private void SetPhaseText(string text)
        {
            if (_phaseText != null)
            {
                _phaseText.text = text;
            }
            if (_errorText != null)
            {
                _errorText.text = string.Empty;
            }
        }

        private void SetProgress(float value)
        {
            if (_progressFill != null)
            {
                _progressFill.fillAmount = Mathf.Clamp01(value);
            }
        }

        private void ShowError(Exception exception)
        {
            if (_phaseText != null)
            {
                _phaseText.text = "启动失败";
            }
            if (_errorText != null)
            {
                _errorText.text = $"{PhaseName(_currentPhase)}失败：{exception.Message}";
            }
            if (_retryButton != null)
            {
                _retryButton.gameObject.SetActive(true);
            }
            SetProgress(0f);
        }

        private static string PhaseName(BootPhase phase)
        {
            switch (phase)
            {
                case BootPhase.InitializingAssets:
                    return "初始化资源包";
                case BootPhase.LoadingConfig:
                    return "加载配置表";
                case BootPhase.CreatingModules:
                    return "创建模块";
                case BootPhase.LoadingScene:
                    return "加载场景";
                default:
                    return phase.ToString();
            }
        }
    }
}
