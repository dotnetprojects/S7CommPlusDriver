#region License
/******************************************************************************
 * S7CommPlusDriver
 *
 * Copyright (C) 2023 Thomas Wiens, th.wiens@gmx.de
 *
 * This file is part of S7CommPlusDriver.
 *
 * S7CommPlusDriver is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Lesser General Public License as
 * published by the Free Software Foundation, either version 3 of the
 * License, or (at your option) any later version.
 /****************************************************************************/
#endregion

using System;
using System.Collections.Generic;
using System.Linq;

namespace S7CommPlusDriver.Alarming
{
    public class S7CommPlusAlarmTexts
    {
        public int LanguageId;
        public string Infotext = String.Empty;
        public string AlarmText = String.Empty;
        public string AdditionalText1 = String.Empty;
        public string AdditionalText2 = String.Empty;
        public string AdditionalText3 = String.Empty;
        public string AdditionalText4 = String.Empty;
        public string AdditionalText5 = String.Empty;
        public string AdditionalText6 = String.Empty;
        public string AdditionalText7 = String.Empty;
        public string AdditionalText8 = String.Empty;
        public string AdditionalText9 = String.Empty;
        
        // These two values we get in addition when browsing for the alarmtexts
        // Don't know if they are useful for something.
        public ushort UnknownValue1;
        public ushort UnknownValue2;

        // Invariant ProDiag templates can reference language-specific text lists.
        // Clone before expanding associated values, preserving explicit translations.
        internal static void AddInvariantTranslations(Dictionary<int, S7CommPlusAlarmTexts> texts, IEnumerable<int> languages)
        {
            if (!texts.TryGetValue(127, out var template) && !texts.TryGetValue(0, out template))
                return;

            foreach (var language in languages)
            {
                if (language <= 0 || texts.ContainsKey(language))
                    continue;

                var copy = (S7CommPlusAlarmTexts)template.MemberwiseClone();
                copy.LanguageId = language;
                texts.Add(language, copy);
            }
        }

        internal static S7CommPlusAlarmTexts FromNotificationBlob(ValueBlobSparseArray blob, int languageId)
        {
            var languages = FromNotificationBlobAllLanguages(blob);
            if (languages.TryGetValue(languageId, out var texts))
            {
                return texts;
            }

            return new S7CommPlusAlarmTexts { LanguageId = languageId };
        }

        internal static Dictionary<int, S7CommPlusAlarmTexts> FromNotificationBlobAllLanguages(ValueBlobSparseArray blob)
        {
            string s;
            int lcid;
            int textid;
            var textsByLanguage = new Dictionary<int, S7CommPlusAlarmTexts>();
            foreach (var v in blob.Value)
            {
                s = Utils.GetUtfString(v.Value.value, 0, (uint)v.Value.value.Length);
                // Values in older CPUs, from: 0xa09c8001..0xa09c800b (2694610945..2694610955)
                // Current CPUs use:           0x04070001..0x0407000b (  67567617..  67567627)
                // Where the left word is the language ID, 0x0407 = 1031, and the right word is the text id.
                // The blob may contain several languages. If you need them all, you need to call this multiple times.
                lcid = (int)(v.Key >> 16);
                textid = (int)(v.Key & 0xffff);
                if (!textsByLanguage.TryGetValue(lcid, out var at))
                {
                    at = new S7CommPlusAlarmTexts { LanguageId = lcid };
                    textsByLanguage.Add(lcid, at);
                }

                switch (textid)
                {
                    case 1:
                        at.Infotext = s;
                        break;
                    case 2:
                        at.AlarmText = s;
                        break;
                    case 3:
                        at.AdditionalText1 = s;
                        break;
                    case 4:
                        at.AdditionalText2 = s;
                        break;
                    case 5:
                        at.AdditionalText3 = s;
                        break;
                    case 6:
                        at.AdditionalText4 = s;
                        break;
                    case 7:
                        at.AdditionalText5 = s;
                        break;
                    case 8:
                        at.AdditionalText6 = s;
                        break;
                    case 9:
                        at.AdditionalText7 = s;
                        break;
                    case 10:
                        at.AdditionalText8 = s;
                        break;
                    case 11:
                        at.AdditionalText9 = s;
                        break;
                }
            }

            return textsByLanguage;
        }

        internal void ApplyAssociatedValues(S7CommPlusAlarmAssociatedValues associatedValues)
        {
            ApplyAssociatedValues(associatedValues, null);
        }

        internal void ApplyAssociatedValues(S7CommPlusAlarmAssociatedValues associatedValues, Func<string, long, int, string> textListResolver)
        {
            Infotext = FormatText(Infotext, associatedValues, textListResolver);
            AlarmText = FormatText(AlarmText, associatedValues, textListResolver);
            AdditionalText1 = FormatText(AdditionalText1, associatedValues, textListResolver);
            AdditionalText2 = FormatText(AdditionalText2, associatedValues, textListResolver);
            AdditionalText3 = FormatText(AdditionalText3, associatedValues, textListResolver);
            AdditionalText4 = FormatText(AdditionalText4, associatedValues, textListResolver);
            AdditionalText5 = FormatText(AdditionalText5, associatedValues, textListResolver);
            AdditionalText6 = FormatText(AdditionalText6, associatedValues, textListResolver);
            AdditionalText7 = FormatText(AdditionalText7, associatedValues, textListResolver);
            AdditionalText8 = FormatText(AdditionalText8, associatedValues, textListResolver);
            AdditionalText9 = FormatText(AdditionalText9, associatedValues, textListResolver);
        }

        private string FormatText(string text, S7CommPlusAlarmAssociatedValues associatedValues)
        {
            return FormatText(text, associatedValues, null);
        }

        private string FormatText(string text, S7CommPlusAlarmAssociatedValues associatedValues, Func<string, long, int, string> textListResolver)
        {
            return S7CommPlusAlarmTextFormatter.Format(text, associatedValues, LanguageId, textListResolver).Replace("\\n", Environment.NewLine);
        }

        public override string ToString()
        {
            string s = "<S7CommPlusAlarmTexts LanguageId=\"" +  LanguageId.ToString() + "\">" + Environment.NewLine;
            s += "<Infotext>" + Infotext.ToString() + "</Infotext>" + Environment.NewLine;
            s += "<AlarmText>" + AlarmText.ToString() + "</AlarmText>" + Environment.NewLine;
            s += "<AdditionalText1>" + AdditionalText1.ToString() + "</AdditionalText1>" + Environment.NewLine;
            s += "<AdditionalText2>" + AdditionalText2.ToString() + "</AdditionalText2>" + Environment.NewLine;
            s += "<AdditionalText3>" + AdditionalText3.ToString() + "</AdditionalText3>" + Environment.NewLine;
            s += "<AdditionalText4>" + AdditionalText4.ToString() + "</AdditionalText4>" + Environment.NewLine;
            s += "<AdditionalText5>" + AdditionalText5.ToString() + "</AdditionalText5>" + Environment.NewLine;
            s += "<AdditionalText6>" + AdditionalText6.ToString() + "</AdditionalText6>" + Environment.NewLine;
            s += "<AdditionalText7>" + AdditionalText7.ToString() + "</AdditionalText7>" + Environment.NewLine;
            s += "<AdditionalText8>" + AdditionalText8.ToString() + "</AdditionalText8>" + Environment.NewLine;
            s += "<AdditionalText9>" + AdditionalText9.ToString() + "</AdditionalText9>" + Environment.NewLine;
            s += "</S7CommPlusAlarmTexts>" + Environment.NewLine;
            return s;
        }

        internal static S7CommPlusAlarmTexts FirstOrEmpty(Dictionary<int, S7CommPlusAlarmTexts> textsByLanguage)
        {
            if (textsByLanguage == null || textsByLanguage.Count == 0)
            {
                return new S7CommPlusAlarmTexts();
            }

            return textsByLanguage.OrderBy(pair => pair.Key).First().Value;
        }
    }
}
