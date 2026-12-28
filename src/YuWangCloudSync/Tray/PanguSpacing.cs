using System.Text.RegularExpressions;

namespace YuWangCloudSync.Tray;

// Port of vinta/pangu.js 11.0.0, src/shared/index.ts (spaceText).
/*
The MIT License (MIT)

Copyright (c) 2013 Vinta

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
*/
internal static class PanguSpacing
{
    internal const int Tracking = 250;

    private static bool IsCjk(char c) => c is
        >= '\u2e80' and <= '\u2eff' or >= '\u2f00' and <= '\u2fdf' or
        >= '\u3040' and <= '\u30fa' or >= '\u30fc' and <= '\u312f' or
        >= '\u3200' and <= '\u32ff' or >= '\u3400' and <= '\u4dbf' or
        >= '\u4e00' and <= '\u9fff' or >= '\uf900' and <= '\ufaff';

    // UTF-16 offsets into the original string. Plain labels never initialize the regex table.
    internal static List<int>? Boundaries(string text)
    {
        if (text.Length < 2) return null;
        bool cjk = false, complex = false;
        List<int>? gaps = null;
        int previous = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            int kind = IsCjk(c) ? 1 : char.IsAsciiLetterOrDigit(c) ? 2 : 0;
            cjk |= kind == 1;
            if (kind == 0 && !char.IsWhiteSpace(c) && !"，。！？：；、（）「」『』【】《》".Contains(c))
                complex = true;
            if (complex && cjk) break;
            if (kind != 0 && previous != 0 && previous != kind) (gaps ??= []).Add(i);
            previous = kind;
        }
        if (!cjk || !complex) return gaps;

        string spaced;
        try { spaced = Rules.Space(text); }
        catch (RegexMatchTimeoutException) { return null; }
        if (text == spaced) return null;

        // Ignore normalization, removals and existing spaces; never display the scratch string.
        gaps = null;
        int j = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ') continue;
            int start = j;
            while (j < spaced.Length && spaced[j] == ' ') j++;
            if (j == spaced.Length || (spaced[j] != text[i] &&
                !(spaced[j] == '・' && text[i] is '·' or '•' or '‧'))) return null;
            if (j > start && i > 0 && !char.IsWhiteSpace(text[i - 1]) && !char.IsWhiteSpace(text[i]))
                (gaps ??= []).Add(i);
            j++;
        }
        return gaps;
    }

    private static class Rules
    {
        // JS word boundaries are ASCII, including next to Han characters.
        private static Regex Rule(string pattern) => new(
            pattern.Replace(@"\b", @"(?:(?<=[a-zA-Z0-9_])(?![a-zA-Z0-9_])|(?<![a-zA-Z0-9_])(?=[a-zA-Z0-9_]))"),
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));

        private const string CjkRadicalsSupplement = "\u2e80-\u2eff";
        private const string KangxiRadicals = "\u2f00-\u2fdf";
        private const string Hiragana = "\u3040-\u309f";
        private const string KatakanaNoMiddleDot = "\u30a0-\u30fa\u30fc-\u30ff";
        private const string Bopomofo = "\u3100-\u312f";
        private const string EnclosedCjkLettersAndMonths = "\u3200-\u32ff";
        private const string CjkUnifiedIdeographsExtensionA = "\u3400-\u4dbf";
        private const string CjkUnifiedIdeographs = "\u4e00-\u9fff";
        private const string CjkCompatibilityIdeographs = "\uf900-\ufaff";
        private const string GreekAndCoptic = "\u0370-\u03ff";
        private const string Latin1SupplementAfterNbsp = "\u00a1-\u00ff";
        private const string NumberForms = "\u2150-\u218f";
        private const string LetterlikeSymbols = "\u2100-\u214f";
        private const string Dingbats = "\u2700-\u27bf";
        private const string SuperscriptSuffixes = "\u00ae\u00b2\u00b3\u00b9\u2070\u2071\u2074-\u207c\u207e\u207f\u2120\u2122";
        private const string Cjk = CjkRadicalsSupplement + KangxiRadicals + Hiragana + KatakanaNoMiddleDot + Bopomofo + EnclosedCjkLettersAndMonths + CjkUnifiedIdeographsExtensionA + CjkUnifiedIdeographs + CjkCompatibilityIdeographs;
        private const string An = "A-Za-z0-9";
        private const string A = "A-Za-z";
        private const string Operators = "\\*=&\\-";
        private const string GradeOperators = "\\+\\-\\*";
        private const string Quotes = "`\"\u05f4";
        private const string LeftBracketsBasic = "\\(\\[\\{";
        private const string RightBracketsBasic = "\\)\\]\\}";
        private const string LeftBracketsExtended = "\\(\\[\\{<>\u201c";
        private const string RightBracketsExtended = "\\)\\]\\}<>\u201d";
        private const string AnsCjkAfter = A + GreekAndCoptic + "0-9@\\$%\\^&\\*\\-\\+\\\\=" + Latin1SupplementAfterNbsp + NumberForms + Dingbats + LetterlikeSymbols;
        private const string AnsBeforeCjk = A + GreekAndCoptic + "0-9\\$%\\^&\\*\\-\\+\\\\=" + Latin1SupplementAfterNbsp + NumberForms + Dingbats + LetterlikeSymbols + SuperscriptSuffixes;
        private const string FilePathDirs = "home|root|usr|etc|var|opt|tmp|dev|mnt|proc|sys|bin|boot|lib|media|run|sbin|srv|node_modules|path|project|src|dist|test|tests|docs|templates|assets|public|static|config|scripts|tools|build|out|target|your|\\.claude|\\.git|\\.vscode";
        private const string FilePathChars = "[A-Za-z0-9_\\-\\.@\\+\\*]+";
        private const string UnixAbsoluteFilePathPattern = "/(?:\\.?(?:" + FilePathDirs + ")|\\.(?:[A-Za-z0-9_\\-]+))(?:/" + FilePathChars + ")*";
        private const string UnixRelativeFilePathPattern = "(?:\\./)?(?:" + FilePathDirs + ")(?:/" + FilePathChars + ")+";
        private const string WindowsFilePathPattern = "[A-Z]:\\\\[A-Za-z0-9_\\-. ]+(?:\\\\[A-Za-z0-9_\\-. ]+)*\\\\?";
        private static readonly Regex CjkPunctuation = Rule("([" + Cjk + "])([!;,\\?:]+)(?=[" + Cjk + An + "])");
        private static readonly Regex PunctuationCjk = Rule("([!;,\\?]+)(?=[" + Cjk + "])");
        private static readonly Regex CjkTilde = Rule("([" + Cjk + "])(~+)(?!=)(?=[" + Cjk + An + "])");
        private static readonly Regex CjkTildeEquals = Rule("([" + Cjk + "])(~=)");
        private static readonly Regex CjkPeriod = Rule("([" + Cjk + "])(\\.)(?![" + An + "\\./])(?=[" + Cjk + An + "])");
        private static readonly Regex AnPeriodCjk = Rule("([" + An + "])(\\.)([" + Cjk + "])");
        private static readonly Regex AnColonCjk = Rule("([" + An + "])(:)([" + Cjk + "])");
        private const string Emoticon = ":-?\\)|:-?\\((?![^()\\n]*\\))|:[DPp](?![" + An + "])";
        private static readonly Regex CjkEmoticon = Rule("([" + Cjk + "])(" + Emoticon + ")");
        private static readonly Regex EmoticonCjk = Rule("(" + Emoticon + ")([" + Cjk + "])");
        private static readonly Regex DotsCjk = Rule("([\\.]{2,}|\u2026)([" + Cjk + "])");
        private static readonly Regex CjkQuote = Rule("([" + Cjk + "])([" + Quotes + "])");
        private static readonly Regex QuoteCjk = Rule("([" + Quotes + "])([" + Cjk + "])");
        private static readonly Regex FixQuoteAnyQuote = Rule("([" + Quotes + "]+)[ ]*([\\s\\S]+?)[ ]*([" + Quotes + "]+)");
        private static readonly Regex QuoteAn = Rule("([\u201d])([" + An + "])");
        private static readonly Regex CjkQuoteAn = Rule("([" + Cjk + "])(\")([" + An + "])");
        private static readonly Regex CjkSingleQuoteButPossessive = Rule("([" + Cjk + "])('[^s])");
        private static readonly Regex SingleQuoteCjk = Rule("(')([" + Cjk + "])");
        private static readonly Regex FixPossessiveSingleQuote = Rule("([" + An + Cjk + "])( )('s)");
        private static readonly Regex SingleQuotePureCjk = Rule("(')([" + Cjk + "]+)(')");
        private static readonly Regex HashAnsCjkHash = Rule("([" + Cjk + "])(#)([" + Cjk + "]+)(#)([" + Cjk + "])");
        private static readonly Regex CjkHash = Rule("([" + Cjk + "])(#([^ \u00a0]))");
        private static readonly Regex HashCjk = Rule("(([^ \u00a0/])#)([" + Cjk + "])");
        private const string ProductName = "Apple TV|CATCHPLAY|[Dd]iscovery|Disney|ESPN|Fitness|iCloud|mo ?店|Paramount|PS";
        private const string ProductNameInCjk = "公視|影劇館";
        private const string ProductTier = "Pro";
        private const string CreditRating = "(?:tw)?(?:AA|BBB|BB|CCC)|tw[AB]";
        private const string MultiLetterBloodType = "AB|RhD|Rh";
        private const string NameSuffix = "(?:(?<![A-Za-z0-9])(?:(?:" + ProductName + "|" + ProductTier + ")\\+|(?:" + CreditRating + "|" + MultiLetterBloodType + ")[+-])|(?:" + ProductNameInCjk + ")\\+)";
        private static readonly Regex NameSuffixAtEnd = Rule(NameSuffix + "$");
        private static readonly Regex ClosingAfterSuffix = Rule("[/)\\]}\uff09\u3011\u3015\u3009\u300b\u300d\u300f\uff0c\u3002\u3001\uff1b\uff1a\uff01\uff1f]");
        private static readonly Regex CjkOperatorAns = Rule("([" + Cjk + "])(?!\\*\\[)([" + Operators + "])([" + An + LeftBracketsBasic + "])");
        private static readonly Regex AnsOperatorCjk = Rule("([" + An + RightBracketsBasic + "])([" + Operators + "])(?<!" + NameSuffix + ")([" + Cjk + "])");
        private static readonly Regex HyphenCjkContact = Rule("[" + Cjk + "]\\-|\\-[" + Cjk + "]");
        private static readonly Regex HyphenSeparator = Rule("(?<=[" + RightBracketsBasic + "])\\-(?=[" + LeftBracketsBasic + "])");
        private static readonly Regex PipeCjkContact = Rule("[" + Cjk + "]\\||\\|[" + Cjk + "]");
        private static readonly Regex PipeSeparator = Rule("([^\\s|])[ ]*(\\|+)[ ]*(?=[^\\s|])");
        private static readonly Regex PlusCjkContact = Rule("[" + Cjk + "]\\+|\\+[" + Cjk + "]");
        private static readonly Regex PlusSeparator = Rule("(?<=[^\\s+\uff0c\u3002\uff1b\uff1a\uff01\uff1f\u3001\uff08\uff09\u300c\u300d\u300e\u300f\u3010\u3011\u300a\u300b])\\+(?=[^\\s+\uff0c\u3002\uff1b\uff1a\uff01\uff1f\u3001\uff08\uff09\u300c\u300d\u300e\u300f\u3010\u3011\u300a\u300b])");
        private static readonly Regex RightBracketPlusFullWidthLeftBracket = Rule("(?<=[" + RightBracketsBasic + "])\\+(?=[\uff08\u300c\u300e\u3010\u300a])");
        private static readonly Regex SingleLetterGradeCjk = Rule("\\b([" + A + "])([" + GradeOperators + "])([" + Cjk + "])");
        private static readonly Regex CjkSignDigit = Rule("([" + Cjk + "])(\\+)([0-9])");
        private static readonly Regex CjkHyphenFlag = Rule("([" + Cjk + "])(\\-)([a-z])\\b");
        private static readonly Regex DigitPlusCjk = Rule("\\b([0-9]+)(\\+)([" + Cjk + "])");
        private static readonly Regex CjkLessThan = Rule("([" + Cjk + "])(<)([" + An + "])");
        private static readonly Regex LessThanCjk = Rule("([" + An + "])(<)([" + Cjk + "])");
        private static readonly Regex CjkGreaterThan = Rule("([" + Cjk + "])(>)([" + An + "])");
        private static readonly Regex GreaterThanCjk = Rule("([" + An + "])(>)([" + Cjk + "])");
        private static readonly Regex CjkLeftBracket = Rule("([" + Cjk + "])([" + LeftBracketsExtended + "])");
        private static readonly Regex RightBracketCjk = Rule("([" + RightBracketsExtended + "])([" + Cjk + "])");
        private static readonly Regex AnsCjkLeftBracketAnyRightBracket = Rule("([" + An + Cjk + "])[ ]*([\u201c])([" + An + Cjk + "\\-_ ]+)([\u201d])");
        private static readonly Regex LeftBracketAnyRightBracketAnsCjk = Rule("([\u201c])([" + An + Cjk + "\\-_ ]+)([\u201d])[ ]*([" + An + Cjk + "])");
        private static readonly Regex AnsCjkRightQuoteAnyRightQuote = Rule("([" + An + Cjk + "])[ ]*(?<![\u201c][^\u201c\u201d\n]*)([\u201d])[ ]*([" + An + Cjk + "\\-_ ]+?)[ ]*([\u201d])");
        private static readonly Regex AnLeftBracket = Rule("([" + An + "])(?<!\\.[" + An + "]*)([" + LeftBracketsBasic + "])");
        private static readonly Regex RightBracketAn = Rule("([" + RightBracketsBasic + "])([" + An + "])");
        private static readonly Regex CjkUnixAbsoluteFilePath = Rule("([" + Cjk + "])(" + UnixAbsoluteFilePathPattern + ")");
        private static readonly Regex CjkUnixRelativeFilePath = Rule("([" + Cjk + "])(" + UnixRelativeFilePathPattern + ")");
        private static readonly Regex CjkWindowsPath = Rule("([" + Cjk + "])(" + WindowsFilePathPattern + ")");
        private static readonly Regex UnixAbsoluteFilePathSlashCjk = Rule("(" + UnixAbsoluteFilePathPattern + "/)([" + Cjk + "])");
        private static readonly Regex UnixRelativeFilePathSlashCjk = Rule("(" + UnixRelativeFilePathPattern + "/)([" + Cjk + "])");
        private static readonly Regex CjkAns = Rule("([" + Cjk + "])(?![" + SuperscriptSuffixes + "])([" + AnsCjkAfter + "])(?<!" + NameSuffix + ")");
        private static readonly Regex AnsCjk = Rule("([" + AnsBeforeCjk + "])([" + Cjk + "])");
        private static readonly Regex SA = Rule("(%)([" + A + "])");
        private static readonly Regex CopyrightDigit = Rule("(\u00a9)([0-9])");
        private static readonly Regex MiddleDot = Rule("(?<![ \u00a0\u00b7\u2022\u2027])[\u00b7\u2022\u2027](?![ \u00a0\u00b7\u2022\u2027])");
        private static readonly Regex BareHtmlTag = Rule("^<([a-zA-Z][a-zA-Z0-9]*)\\s*\\/?>$");
        private static readonly Regex ClosingHtmlTag = Rule("<\\/([a-zA-Z][a-zA-Z0-9]*)");
        private static readonly Regex CjkHtmlTagMention = Rule("([" + Cjk + "])(?=\uE004)");
        private static readonly Regex HtmlTagMentionCjk = Rule("(?<=\uE005)([" + Cjk + "])");
        private static readonly Regex HttpUrl = Rule("(?<![A-Za-z0-9])https?:\\/\\/[^\\s<>\"`\u3000-\u303f\uff00-\uffef\u2018\u2019\u201c\u201d\u2026\ue000-\uf8ff]+");
        private static readonly Regex HttpUrlTrailingPunctuation = Rule("[.,;:!?'\"]+$");
        private static readonly Regex CjkHttpUrl = Rule("([" + Cjk + "])(?=\uE00A)");
        private static readonly Regex HtmlTagPattern = Rule("<\\/?[a-zA-Z][a-zA-Z0-9]*(?:\\s+[^>]*)?>");
        private static readonly Regex CompoundWordPattern = Rule("\\b(?:[A-Za-z0-9]*[a-z][A-Za-z0-9]*-[A-Za-z0-9]+|[A-Za-z0-9]+-[A-Za-z0-9]*[a-z][A-Za-z0-9]*|[A-Za-z]+-[0-9]+|[A-Za-z]+[0-9]+-[A-Za-z0-9]+)(?:-[A-Za-z0-9]+)*\\b");

        private static readonly Regex Code = Rule("`([^`]+)`");
        private static readonly Regex Attribute = Rule("([A-Za-z0-9_]+)=([\"'])([\\s\\S]*?)\\2");
        private static readonly Regex[] Brackets =
        [
            Rule(@"<([^<>]*)>"), Rule(@"\(([^()]*)\)"),
            Rule(@"\[([^\[\]]*)\]"), Rule(@"\{([^{}]*)\}")
        ];
        private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta",
            "param", "source", "track", "wbr"
        };

        private sealed class Protected(string prefix, char suffix)
        {
            private readonly List<string> _items = [];

            internal string Store(string item)
            {
                _items.Add(item);
                return prefix + (_items.Count - 1) + suffix;
            }

            internal string Restore(string s)
            {
                if (_items.Count == 0) return s;
                return Rule(prefix + "([0-9]+)" + suffix).Replace(s, m =>
                    int.TryParse(m.Groups[1].Value, out int i) && i < _items.Count ? _items[i] : m.Value);
            }
        }

        internal static string Space(string s)
        {
            if (s.Length < 2 || !s.Any(IsCjk)) return s;
            var code = new Protected("\ue000BACKTICK_CONTENT_", '\ue001');
            var urls = new Protected("\ue00aHTTP_URL_PLACEHOLDER_", '\ue00b');
            var tags = new Protected("\ue002HTML_TAG_PLACEHOLDER_", '\ue003');
            var mentions = new Protected("\ue004HTML_TAG_MENTION_", '\ue005');
            s = Code.Replace(s, m => "`" + code.Store(m.Groups[1].Value) + "`");
            s = HttpUrl.Replace(s, m =>
            {
                string url = m.Value;
                int extra = url.Count(c => c == ')') - url.Count(c => c == '(');
                while (true)
                {
                    url = HttpUrlTrailingPunctuation.Replace(url, "");
                    if (!url.EndsWith(')') || extra-- <= 0) break;
                    url = url[..^1];
                }
                return urls.Store(url) + m.Value[url.Length..];
            });
            bool html = s.Contains('<');
            if (html)
            {
                var closed = ClosingHtmlTag.Matches(s).Select(m => m.Groups[1].Value)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                s = HtmlTagPattern.Replace(s, m =>
                {
                    var bare = BareHtmlTag.Match(m.Value);
                    string name = bare.Groups[1].Value;
                    if (bare.Success && !VoidTags.Contains(name) && !closed.Contains(name))
                        return mentions.Store(m.Value);
                    return tags.Store(Attribute.Replace(m.Value, a =>
                        a.Groups[1].Value + "=" + a.Groups[2].Value + Space(a.Groups[3].Value) + a.Groups[2].Value));
                });
            }

            s = MiddleDot.Replace(s, "・");
            s = DotsCjk.Replace(s, "$1 $2");
            s = CjkEmoticon.Replace(s, "$1 $2");
            s = EmoticonCjk.Replace(s, "$1 $2");
            s = CjkPunctuation.Replace(s, "$1$2 ");
            s = PunctuationCjk.Replace(s, "$1 ");
            s = CjkTilde.Replace(s, "$1$2 ");
            s = CjkTildeEquals.Replace(s, "$1 $2 ");
            s = CjkPeriod.Replace(s, "$1$2 ");
            s = AnPeriodCjk.Replace(s, "$1$2 $3");
            s = AnColonCjk.Replace(s, "$1$2 $3");
            s = CjkQuote.Replace(s, "$1 $2");
            s = QuoteCjk.Replace(s, "$1 $2");
            s = FixQuoteAnyQuote.Replace(s, "$1$2$3");
            s = QuoteAn.Replace(s, "$1 $2");
            s = CjkQuoteAn.Replace(s, "$1$2 $3");
            s = FixPossessiveSingleQuote.Replace(s, "$1's");
            var quotes = new Protected("\ue006SINGLE_QUOTE_CJK_PLACEHOLDER_", '\ue007');
            s = SingleQuotePureCjk.Replace(s, m => quotes.Store(m.Value));
            s = CjkSingleQuoteButPossessive.Replace(s, "$1 $2");
            s = SingleQuoteCjk.Replace(s, "$1 $2");
            s = quotes.Restore(s);
            s = HashAnsCjkHash.Replace(s, "$1 $2$3$4 $5");
            s = CjkHash.Replace(s, "$1 $2");
            s = HashCjk.Replace(s, "$1 $3");

            var compounds = new Protected("\ue008COMPOUND_WORD_PLACEHOLDER_", '\ue009');
            s = CompoundWordPattern.Replace(s, m => compounds.Store(m.Value));
            s = SingleLetterGradeCjk.Replace(s, "$1$2 $3");
            s = CjkSignDigit.Replace(s, "$1 $2$3");
            s = CjkHyphenFlag.Replace(s, "$1 $2$3");
            s = DigitPlusCjk.Replace(s, "$1$2 $3");
            if (s.Contains('+') || s.Contains('-'))
                s = string.Join("\n", s.Split('\n').Select(line => SpaceSigns(line, compounds)));
            s = CjkOperatorAns.Replace(s, "$1 $2 $3");
            s = AnsOperatorCjk.Replace(s, "$1 $2 $3");
            s = CjkLessThan.Replace(s, "$1 $2 $3");
            s = LessThanCjk.Replace(s, "$1 $2 $3");
            s = CjkGreaterThan.Replace(s, "$1 $2 $3");
            s = GreaterThanCjk.Replace(s, "$1 $2 $3");
            s = CjkUnixAbsoluteFilePath.Replace(s, "$1 $2");
            s = CjkUnixRelativeFilePath.Replace(s, "$1 $2");
            s = CjkWindowsPath.Replace(s, "$1 $2");
            s = UnixAbsoluteFilePathSlashCjk.Replace(s, "$1 $2");
            s = UnixRelativeFilePathSlashCjk.Replace(s, "$1 $2");
            if (s.Contains('|'))
                s = string.Join("\n", s.Split('\n').Select(line =>
                    PipeCjkContact.IsMatch(line) ? PipeSeparator.Replace(line, "$1 $2 ") : line));
            s = FixQuoteAnyQuote.Replace(s, "$1$2$3");
            s = compounds.Restore(s);
            s = CjkLeftBracket.Replace(s, "$1 $2");
            s = RightBracketCjk.Replace(s, "$1 $2");
            s = AnsCjkLeftBracketAnyRightBracket.Replace(s, "$1 $2$3$4");
            s = LeftBracketAnyRightBracketAnsCjk.Replace(s, "$1$2$3 $4");
            s = AnsCjkRightQuoteAnyRightQuote.Replace(s, "$1 $2$3$4");
            s = AnLeftBracket.Replace(s, "$1 $2");
            s = RightBracketAn.Replace(s, "$1 $2");
            s = CjkAns.Replace(s, "$1 $2");
            s = AnsCjk.Replace(s, "$1 $2");
            s = SA.Replace(s, "$1 $2");
            s = CopyrightDigit.Replace(s, "$1 $2");

            foreach (var pair in Brackets)
                s = pair.Replace(s, m => m.Value[0] + m.Groups[1].Value.Trim(' ') + m.Value[^1]);
            if (html)
            {
                s = CjkHtmlTagMention.Replace(s, "$1 ");
                s = HtmlTagMentionCjk.Replace(s, " $1");
                s = tags.Restore(mentions.Restore(s));
            }
            s = CjkHttpUrl.Replace(s, "$1 ");
            return code.Restore(urls.Restore(s));
        }

        private static string SpaceSigns(string line, Protected compounds)
        {
            var result = PlusCjkContact.IsMatch(line) ? PlusSeparator.Replace(line, m =>
            {
                if (!NameSuffixAtEnd.IsMatch(compounds.Restore(line[..(m.Index + 1)]))) return " + ";
                return ClosingAfterSuffix.IsMatch(line[m.Index + 1].ToString()) ? "+" : "+ ";
            }) : line;
            result = RightBracketPlusFullWidthLeftBracket.Replace(result, " +");
            return HyphenCjkContact.IsMatch(result) ? HyphenSeparator.Replace(result, " - ") : result;
        }
    }
}
