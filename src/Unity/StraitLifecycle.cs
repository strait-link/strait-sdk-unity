#nullable enable
using UnityEngine;

namespace Strait
{
    /// <summary>
    /// Feeds Unity's lifecycle to the client (B5 app-state labels; coming back to the front sends saved open reports).
    /// Added by <see cref="StraitUnity.Connect"/> on a hidden object kept across scenes; you don't add it yourself.
    /// </summary>
    public sealed class StraitLifecycle : MonoBehaviour
    {
        internal StraitClient? Client;

        private void OnApplicationPause(bool paused) => Client?.OnAppState(paused ? AppLifecycle.Background : AppLifecycle.Active);
        private void OnApplicationFocus(bool focused) => Client?.OnAppState(focused ? AppLifecycle.Active : AppLifecycle.Inactive);
        private void OnDestroy() => Client?.Stop();
    }
}
