// Just enough UnityEngine surface for the lint build. Signatures follow the Unity scripting API.
#nullable disable
using System;

namespace UnityEngine
{
    public class Object { public static void DontDestroyOnLoad(Object target) { } }
    public class Component : Object { public GameObject gameObject => null; }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { }
    public sealed class GameObject : Object
    {
        public GameObject(string name) { }
        public T AddComponent<T>() where T : Component => null;
    }
    public class TextAsset : Object { public string text => ""; }
    public sealed class SerializeField : Attribute { }
    public enum RuntimePlatform { OSXEditor, Android, IPhonePlayer }
    public static class Application
    {
        public static RuntimePlatform platform => RuntimePlatform.OSXEditor;
        public static string absoluteURL => "";
        public static string identifier => "";
        public static string persistentDataPath => "";
        public static event Action<string> deepLinkActivated { add { } remove { } }
    }
    public static class Resources { public static T Load<T>(string path) where T : Object => null; }
    public static class JsonUtility { public static T FromJson<T>(string json) => default; }
    public static class PlayerPrefs
    {
        public static bool HasKey(string key) => false;
        public static string GetString(string key) => "";
        public static void SetString(string key, string value) { }
        public static void Save() { }
    }
    public static class SystemInfo { public static string deviceModel => ""; }
    public class Display
    {
        public static Display main => null;
        public int systemWidth => 0;
        public int systemHeight => 0;
    }
    public class AndroidJavaObject : IDisposable
    {
        public AndroidJavaObject(string className, params object[] args) { }
        public void Call(string methodName, params object[] args) { }
        public ReturnType Call<ReturnType>(string methodName, params object[] args) => default;
        public FieldType Get<FieldType>(string fieldName) => default;
        public FieldType GetStatic<FieldType>(string fieldName) => default;
        public ReturnType CallStatic<ReturnType>(string methodName, params object[] args) => default;
        public void Dispose() { }
    }
    public class AndroidJavaClass : AndroidJavaObject { public AndroidJavaClass(string className) : base(className) { } }
    public class AndroidJavaProxy { public AndroidJavaProxy(string javaInterface) { } }
    public static class Debug { public static bool isDebugBuild => true; public static void Log(object message) { } }
    public static class GUILayout
    {
        public static bool Button(string text, params object[] options) => false;
        public static void Label(string text, params object[] options) { }
    }
}

namespace UnityEngine.iOS
{
    public static class Device { public static void SetNoBackupFlag(string path) { } }
}
