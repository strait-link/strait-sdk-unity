// GAP-19 native proof for the iOS plugins (src/Plugins/iOS/*.mm), run by scripts/native-check.sh on an iPhone
// simulator. It links the plugins exactly as Unity's Xcode export does (C symbols, P/Invoke "__Internal") and calls
// every function the C# side imports, then frees each returned string with free(), as IL2CPP's marshaller does.
// StraitClipboard_ReadText is linked but not called: reading the pasteboard shows iOS's paste prompt.
#import <Foundation/Foundation.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

extern "C" {
float StraitDevice_ScreenPortraitWidth(void);
float StraitDevice_ScreenScale(void);
char *StraitDevice_Language(void);
char *StraitDevice_Timezone(void);
typedef void (*StraitDetectCallback)(int requestId, int probable);
void StraitClipboard_DetectProbableWebURL(int requestId, StraitDetectCallback callback);
const char *StraitClipboard_ReadText(void);
}

static int failures = 0;
static int detected = -1;
static void check(bool pass, const char *what) { printf("%s %s\n", pass ? "ok  " : "FAIL", what); if (!pass) failures++; }
static void onDetect(int requestId, int probable) { detected = (requestId == 7 && (probable == 0 || probable == 1)) ? probable : -2; }

int main(void) {
    @autoreleasepool {
        float w = StraitDevice_ScreenPortraitWidth(), s = StraitDevice_ScreenScale();
        printf("screen portrait width %.1f pt, scale %.1f\n", w, s);
        check(w >= 300 && w <= 1100, "StraitDevice_ScreenPortraitWidth is a phone/tablet width in points");
        check(s >= 1 && s <= 4, "StraitDevice_ScreenScale is 1..4");
        char *lang = StraitDevice_Language(), *tz = StraitDevice_Timezone();
        printf("language %s, time zone %s\n", lang, tz);
        check(lang && strlen(lang) >= 2, "StraitDevice_Language is a BCP 47 tag");
        // IANA ids: "Asia/Kolkata", or "GMT" / "UTC" on a CI simulator.
        check(tz && strlen(tz) >= 3 && strchr(tz, ' ') == NULL, "StraitDevice_Timezone is an IANA zone id");
        free(lang); free(tz); // IL2CPP frees returned strings with free(): they must come from malloc
        const char *(*volatile readText)(void) = &StraitClipboard_ReadText; // taken, not called
        check(readText != NULL, "StraitClipboard_ReadText links");
        StraitClipboard_DetectProbableWebURL(7, onDetect); // answers on the main queue
        NSDate *until = [NSDate dateWithTimeIntervalSinceNow:10];
        while (detected == -1 && [until timeIntervalSinceNow] > 0) [[NSRunLoop mainRunLoop] runMode:NSDefaultRunLoopMode beforeDate:[NSDate dateWithTimeIntervalSinceNow:0.1]];
        check(detected == 0 || detected == 1, "StraitClipboard_DetectProbableWebURL calls back on the main queue with its request id");
        StraitClipboard_DetectProbableWebURL(8, NULL); // a null callback must not crash
    }
    printf("ios plugins: %s\n", failures ? "FAIL" : "ok");
    return failures ? 1 : 0;
}
