// Native side of StraitUnity.DeviceFields on iOS (Unity has no API for UIScreen.scale or the IANA zone).
// Prefixed names (StraitDevice_*), so the 0.9.x Quick start sample's own StraitDevice.mm can stay in a game.
#import <UIKit/UIKit.h>
static char *StraitDeviceDup(NSString *s) { const char *c = [s UTF8String]; char *r = (char *)malloc(strlen(c) + 1); strcpy(r, c); return r; }
extern "C" {
  float StraitDevice_ScreenPortraitWidth() { CGSize s = UIScreen.mainScreen.bounds.size; return (float)MIN(s.width, s.height); }
  float StraitDevice_ScreenScale() { return (float)UIScreen.mainScreen.scale; }
  char *StraitDevice_Language() { return StraitDeviceDup(NSLocale.preferredLanguages.firstObject ?: @"en"); }
  char *StraitDevice_Timezone() { return StraitDeviceDup(NSTimeZone.localTimeZone.name); }
}
