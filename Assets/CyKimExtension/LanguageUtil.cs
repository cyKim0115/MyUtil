using System;
using UnityEngine;

namespace Util
{
    public class LanguageUtil
    {
        private static string prefsKey = "language_code";

        private static bool HasSaveLanguageCode => PlayerPrefs.HasKey(prefsKey);

        private static string languageCode
        {
            get => PlayerPrefs.GetString(prefsKey);
            set => PlayerPrefs.SetString(prefsKey, value);
        }

        public static SystemLanguage GetLanguageCode()
        {
            if (!HasSaveLanguageCode)
            {
                var systemLang = Application.systemLanguage;

                if (systemLang == SystemLanguage.Unknown)
                {
                    systemLang = SystemLanguage.English;
                }

                languageCode = systemLang.ToString();

                return systemLang;
            }

            // 저장값이 깨졌으면 던지지 않고 영어로 바꿔 저장한다.
            if (!Enum.TryParse(languageCode, out SystemLanguage saved) || saved == SystemLanguage.Unknown)
            {
                saved = SystemLanguage.English;
                languageCode = saved.ToString();
            }

            return saved;
        }

        public static void SetLanguageCode(SystemLanguage language)
        {
            languageCode = language.ToString();
        }
    }
}
