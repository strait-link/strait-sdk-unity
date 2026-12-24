// Quick start: add this component to a GameObject in your first scene.
// It creates one client for the game's lifetime and routes every link: the launch link, links while the game runs,
// and the deferred link after an install. The native bridges (device fields, install time, Play Install Referrer,
// PlayerPrefs) come with the package (StraitUnity.Config). On Android, the Play referrer also needs Google's Install
// Referrer library: EDM4U adds it from the package, else see the README.
// Upgrading from 0.9.x? The old sample's StraitDevice.cs / .mm and PlayerPrefsStore can stay or go: nothing collides.
using System.Collections.Generic;
using Strait;
using UnityEngine;

public class StraitBootstrap : MonoBehaviour
{
    [Tooltip("Dashboard → Get started → Publishable key (st_pub_live_…). Never the secret key.")]
    public string publishableKey = "st_pub_live_…";
    [Tooltip("Your workspace link domain, e.g. https://<your-handle>.strait.link")]
    public string endpoint = "https://<your-handle>.strait.link";

    public static StraitClient Client { get; private set; }

    async void Start()
    {
        DontDestroyOnLoad(gameObject);
        Client = new StraitClient(StraitUnity.Config(publishableKey, endpoint));

        Client.OnLink += e =>                           // past events are replayed to late subscribers
        {
            if (e.Matched) Route(e.Path, e.Params);
            else Debug.Log($"Link not matched: {e.Kind} ({e.Reason})");
        };

        await StraitUnity.Connect(Client);              // links while running + lifecycle, then the launch link and the deferred check
    }

    void Route(string path, IReadOnlyDictionary<string, string> query)
    {
        Debug.Log($"Open {path}");                      // load the right scene / screen here
    }
}
