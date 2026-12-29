#nullable enable
// Strait sample for Unity: add this component to a GameObject in your first scene.
// Keys come from Assets/Resources/strait-config.json (yours, git-ignored), else strait-config.example.json.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Strait;
using UnityEngine;

public class StraitSample : MonoBehaviour
{
    [Serializable]
    class Config { public string publishableKey = ""; public string endpoint = ""; }

    public static StraitClient? Client { get; private set; }
    readonly List<string> _log = new List<string>();

    async void Start()
    {
        DontDestroyOnLoad(gameObject);
        var file = Resources.Load<TextAsset>("strait-config") ?? Resources.Load<TextAsset>("strait-config.example");
        var config = file != null ? JsonUtility.FromJson<Config>(file.text) : new Config();
        if (string.IsNullOrEmpty(config.publishableKey) || config.publishableKey.Contains("REPLACE_ME") || string.IsNullOrEmpty(config.endpoint))
        {
            Add("Copy Assets/Resources/strait-config.example.json to strait-config.json and set your publishable key.");
            return;
        }

        // The native bridges (PlayerPrefs, device fields, install time, Play Install Referrer) come with the package.
        Client = new StraitClient(StraitUnity.Config(config.publishableKey, config.endpoint));
        // Direct links (straitsample://… or verified links) and the deferred link after an install.
        Client.OnLink += e => Add($"{e.Kind} link ({e.Route}, {e.AppState}): matched={e.Matched} path={e.Path ?? "-"}");
        // Setup check in debug builds (contract B23): is this game listed for the link domain? See the Console.
        if (Debug.isDebugBuild) _ = Client.Doctor(Application.identifier, log: Debug.Log);
        // Links while the game runs, lifecycle, then the link that launched the game and the deferred check once per install.
        await StraitUnity.Connect(Client);
    }

    void OnGUI()
    {
        if (GUILayout.Button("Log a purchase event")) _ = Purchase();
        lock (_log) foreach (var line in _log) GUILayout.Label(line);
    }

    async Task Purchase()
    {
        if (Client == null) { Add("Set your publishable key first."); return; }
        bool ok = await Client.TrackEvent("purchase", value: 4.99, currency: "USD");
        Add($"event purchase sent: {ok}");
    }

    void Add(string line)
    {
        lock (_log) _log.Add(line);
        Debug.Log("Strait: " + line);
    }
}
