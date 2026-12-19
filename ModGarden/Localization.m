// ============================================================================
// GARDEN LAUNCHER GLOBAL LOCALIZATION ENGINE (Simplified Chinese Default + English + Vietnamese)
// Zero-overhead runtime language switching with live UI reload (0 restart!)
// Chinese strings live in LocalizationZh.m, keyed by the English source string;
// any string without a Chinese entry falls back to English.
// ============================================================================
#import <Foundation/Foundation.h>

static NSString *const kSDVLangDefaultsKey         = @"sdv_launcher_lang_v2";
static NSString *const kSDVLangChosenDefaultsKey   = @"sdv_launcher_lang_chosen_v2";
static NSString *const kSDVLanguageDidChangeNotif  = @"SDVLauncherLanguageDidChangeNotification";

static volatile int32_t gSdvLangLoaded = 0;
static volatile int32_t gSdvLangIsVi   = 0; // 1 = Vietnamese
static volatile int32_t gSdvLangIsZh   = 0; // 1 = Simplified Chinese (zh-Hans, zh fork default); both 0 = English

static NSString *sdvLangConfigFilePath(void) {
    NSString *docs = [NSFileManager.defaultManager URLsForDirectory:NSDocumentDirectory inDomains:NSUserDomainMask].firstObject.path;
    if (!docs.length) return nil;
    return [[docs stringByAppendingPathComponent:@".garden"] stringByAppendingPathComponent:@"sdv_lang.cfg"];
}

static NSString *sdvNormalizeLangCode(NSString *code) {
    NSString *c = [code.lowercaseString stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if ([c isEqualToString:@"vi"]) return @"vi";
    if ([c isEqualToString:@"zh"] || [c hasPrefix:@"zh-"] || [c hasPrefix:@"zh_"]) return @"zh";
    if ([c isEqualToString:@"en"]) return @"en";
    return nil;
}

static void sdvEnsureLangLoaded(void) {
    if (__atomic_load_n(&gSdvLangLoaded, __ATOMIC_ACQUIRE)) return;
    NSString *saved = [NSUserDefaults.standardUserDefaults stringForKey:kSDVLangDefaultsKey];
    if (!saved.length) {
        NSString *cfgPath = sdvLangConfigFilePath();
        if (cfgPath.length) {
            NSString *raw = [NSString stringWithContentsOfFile:cfgPath encoding:NSUTF8StringEncoding error:nil];
            saved = sdvNormalizeLangCode(raw);
            if (saved.length) {
                [NSUserDefaults.standardUserDefaults setObject:saved forKey:kSDVLangDefaultsKey];
                [NSUserDefaults.standardUserDefaults setBool:YES forKey:kSDVLangChosenDefaultsKey];
            }
        }
    }
    NSString *norm = sdvNormalizeLangCode(saved) ?: @"zh"; // zh fork: default Simplified Chinese on first launch
    __atomic_store_n(&gSdvLangIsVi, [norm isEqualToString:@"vi"] ? 1 : 0, __ATOMIC_RELEASE);
    __atomic_store_n(&gSdvLangIsZh, [norm isEqualToString:@"zh"] ? 1 : 0, __ATOMIC_RELEASE);
    __atomic_store_n(&gSdvLangLoaded, 1, __ATOMIC_RELEASE);
    if (norm.length) {
        NSString *cfgPath = sdvLangConfigFilePath();
        if (cfgPath.length && ![NSFileManager.defaultManager fileExistsAtPath:cfgPath]) {
            NSString *dirPath = cfgPath.stringByDeletingLastPathComponent;
            [NSFileManager.defaultManager createDirectoryAtPath:dirPath withIntermediateDirectories:YES attributes:nil error:nil];
            [norm writeToFile:cfgPath atomically:YES encoding:NSUTF8StringEncoding error:nil];
        }
    }
}

static inline BOOL sdvIsVietnamese(void) {
    sdvEnsureLangLoaded();
    return __atomic_load_n(&gSdvLangIsVi, __ATOMIC_ACQUIRE) != 0;
}

static inline BOOL sdvIsChinese(void) {
    sdvEnsureLangLoaded();
    return __atomic_load_n(&gSdvLangIsZh, __ATOMIC_ACQUIRE) != 0;
}

static inline NSString *sdvCurrentLangCode(void) {
    if (sdvIsChinese()) return @"zh";
    return sdvIsVietnamese() ? @"vi" : @"en";
}

#import "LocalizationZh.m"

static inline NSString *SDVL(NSString *en, NSString *vi) {
    if (sdvIsChinese()) return sdvZhTranslation(en) ?: (en ?: vi ?: @"");
    return sdvIsVietnamese() ? (vi ?: en ?: @"") : (en ?: vi ?: @"");
}

static BOOL sdvNeedsFirstLaunchLanguagePicker(void) {
    sdvEnsureLangLoaded();
    if ([NSUserDefaults.standardUserDefaults boolForKey:kSDVLangChosenDefaultsKey]) {
        return NO;
    }
    NSString *cfgPath = sdvLangConfigFilePath();
    if (cfgPath.length && [NSFileManager.defaultManager fileExistsAtPath:cfgPath]) {
        [NSUserDefaults.standardUserDefaults setBool:YES forKey:kSDVLangChosenDefaultsKey];
        return NO;
    }
    return YES;
}

static void sdvSetLauncherLanguage(NSString *langCode, BOOL markChosen) {
    NSString *norm = sdvNormalizeLangCode(langCode) ?: @"en";
    __atomic_store_n(&gSdvLangIsVi, [norm isEqualToString:@"vi"] ? 1 : 0, __ATOMIC_RELEASE);
    __atomic_store_n(&gSdvLangIsZh, [norm isEqualToString:@"zh"] ? 1 : 0, __ATOMIC_RELEASE);
    __atomic_store_n(&gSdvLangLoaded, 1, __ATOMIC_RELEASE);

    [NSUserDefaults.standardUserDefaults setObject:norm forKey:kSDVLangDefaultsKey];
    if (markChosen) {
        [NSUserDefaults.standardUserDefaults setBool:YES forKey:kSDVLangChosenDefaultsKey];
    }

    NSString *cfgPath = sdvLangConfigFilePath();
    if (cfgPath.length) {
        NSString *dirPath = cfgPath.stringByDeletingLastPathComponent;
        [NSFileManager.defaultManager createDirectoryAtPath:dirPath withIntermediateDirectories:YES attributes:nil error:nil];
        [norm writeToFile:cfgPath atomically:YES encoding:NSUTF8StringEncoding error:nil];
    }

    dispatch_async(dispatch_get_main_queue(), ^{
        [NSNotificationCenter.defaultCenter postNotificationName:kSDVLanguageDidChangeNotif object:nil userInfo:@{@"lang": norm}];
    });
}
