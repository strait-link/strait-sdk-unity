// GAP-19 native proof for the Android bridge (src/Unity/StraitUnity.cs). Unity's AndroidJavaClass / AndroidJavaObject /
// AndroidJavaProxy find classes, methods and fields by name and JNI type at run time, so a typo or a wrong type is
// a crash on the phone, not a build error. This checks every name the bridge uses against the real Android API
// (android.jar) and Google's Install Referrer library (installreferrer-2.2 classes.jar), by reflection, with the
// exact types the C# side asks for. Run by scripts/native-check.sh; UnityBridgeLayoutTests keeps it in step with
// StraitUnity.cs (every string literal in its Android blocks must appear here).
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;
import java.util.ArrayList;
import java.util.List;

public final class JniCheck {
    private static final List<String> failures = new ArrayList<>();
    private static int checks;

    // Unity's own class (in the player, not in android.jar): AndroidJavaClass("com.unity3d.player.UnityPlayer")
    // .GetStatic<AndroidJavaObject>("currentActivity") is Unity's documented way to reach the Activity.
    static final String[] UNITY_OWNED = { "com.unity3d.player.UnityPlayer", "currentActivity" };

    public static void main(String[] args) throws Exception {
        // DeviceFields()
        method("android.app.Activity", "getResources", false, "android.content.res.Resources");
        method("android.content.res.Resources", "getDisplayMetrics", false, "android.util.DisplayMetrics");
        field("android.util.DisplayMetrics", "density", float.class);                  // dm.Get<float>
        method("java.util.Locale", "getDefault", true, "java.util.Locale");             // CallStatic<AndroidJavaObject>
        method("java.util.Locale", "toLanguageTag", false, "java.lang.String");         // Call<string>
        method("java.util.TimeZone", "getDefault", true, "java.util.TimeZone");
        method("java.util.TimeZone", "getID", false, "java.lang.String");
        // DeviceClass()
        method("android.content.res.Resources", "getConfiguration", false, "android.content.res.Configuration");
        field("android.content.res.Configuration", "smallestScreenWidthDp", int.class); // conf.Get<int>
        // InstallTime(): pm.Call<AndroidJavaObject>("getPackageInfo", string, int)
        method("android.app.Activity", "getPackageManager", false, "android.content.pm.PackageManager");
        method("android.app.Activity", "getPackageName", false, "java.lang.String");
        method("android.content.pm.PackageManager", "getPackageInfo", false, "android.content.pm.PackageInfo",
                String.class, int.class);
        field("android.content.pm.PackageInfo", "firstInstallTime", long.class);         // info.Get<long>
        // PlayInstallReferrer(): newBuilder(activity) takes a Context; Unity passes the Activity.
        Method nb = method("com.android.installreferrer.api.InstallReferrerClient", "newBuilder", true,
                "com.android.installreferrer.api.InstallReferrerClient$Builder", cls("android.content.Context"));
        if (nb != null) ok(nb.getParameterTypes()[0].isAssignableFrom(cls("android.app.Activity")), "newBuilder accepts an Activity");
        method("com.android.installreferrer.api.InstallReferrerClient$Builder", "build", false,
                "com.android.installreferrer.api.InstallReferrerClient");
        method("com.android.installreferrer.api.InstallReferrerClient", "startConnection", false, "void",
                cls("com.android.installreferrer.api.InstallReferrerStateListener"));
        method("com.android.installreferrer.api.InstallReferrerClient", "getInstallReferrer", false,
                "com.android.installreferrer.api.ReferrerDetails");
        method("com.android.installreferrer.api.InstallReferrerClient", "endConnection", false, "void");
        method("com.android.installreferrer.api.ReferrerDetails", "getInstallReferrer", false, "java.lang.String");
        // ReferrerListener : AndroidJavaProxy("com.android.installreferrer.api.InstallReferrerStateListener")
        Class<?> listener = cls("com.android.installreferrer.api.InstallReferrerStateListener");
        ok(listener.isInterface(), "InstallReferrerStateListener is an interface (AndroidJavaProxy needs one)");
        method("com.android.installreferrer.api.InstallReferrerStateListener", "onInstallReferrerSetupFinished", false, "void", int.class);
        method("com.android.installreferrer.api.InstallReferrerStateListener", "onInstallReferrerServiceDisconnected", false, "void");
        // The C# side compares responseCode with 0 for InstallReferrerResponse.OK.
        Field okField = cls("com.android.installreferrer.api.InstallReferrerClient$InstallReferrerResponse").getField("OK");
        ok(okField.getInt(null) == 0, "InstallReferrerResponse.OK == 0");

        System.out.println("android jni: " + (checks - failures.size()) + "/" + checks + " ok");
        for (String f : failures) System.out.println("FAIL " + f);
        System.exit(failures.isEmpty() ? 0 : 1);
    }

    static Class<?> cls(String name) {
        try { return Class.forName(name, false, JniCheck.class.getClassLoader()); }
        catch (ClassNotFoundException e) { throw new IllegalStateException("missing class " + name, e); }
    }

    static Method method(String owner, String name, boolean isStatic, String returns, Class<?>... params) {
        String what = owner + "." + name;
        try {
            Method m = cls(owner).getMethod(name, params);
            ok(Modifier.isStatic(m.getModifiers()) == isStatic, what + (isStatic ? " is static" : " is an instance method"));
            ok(m.getReturnType().getName().equals(returns), what + " returns " + returns + " (got " + m.getReturnType().getName() + ")");
            return m;
        } catch (NoSuchMethodException e) {
            ok(false, what + " exists with the bridge's argument types");
            return null;
        }
    }

    static void field(String owner, String name, Class<?> type) {
        String what = owner + "." + name;
        try {
            Field f = cls(owner).getField(name);
            ok(!Modifier.isStatic(f.getModifiers()), what + " is an instance field");
            ok(f.getType() == type, what + " is " + type + " (got " + f.getType() + ")");
        } catch (NoSuchFieldException e) {
            ok(false, what + " exists");
        }
    }

    static void ok(boolean pass, String what) {
        checks++;
        if (!pass) failures.add(what);
    }
}
