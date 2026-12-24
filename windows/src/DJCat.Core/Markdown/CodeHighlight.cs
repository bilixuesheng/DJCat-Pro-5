using ColorCode;
using ColorCode.Parsing;
using ColorCode.Styling;
using DJCat.Core.Theming;

namespace DJCat.Core.Markdown;

/// <summary>给代码上色。</summary>
public static class CodeHighlight
{
    /// <returns>一段一段的代码，没有颜色的用正文的颜色；不认识的语言整段不上色。</returns>
    public static IReadOnlyList<(string Text, Argb? Color)> Read(string code, string language, bool dark) =>
        language.Length > 0 && Languages.FindById(language) is { } known ? new Colorizer(dark).Read(code, known) : [(code, null)];

    private sealed class Colorizer(bool dark) : CodeColorizerBase(dark ? StyleDictionary.DefaultDark : StyleDictionary.DefaultLight, null)
    {
        private readonly List<(string, Argb?)> _pieces = [];

        public List<(string, Argb?)> Read(string code, ILanguage language)
        {
            languageParser.Parse(code, language, Write);
            return _pieces;
        }

        protected override void Write(string text, IList<Scope> scopes) => Write(text, 0, text.Length, scopes, null);

        private void Write(string text, int start, int end, IEnumerable<Scope> scopes, Argb? color)
        {
            foreach (var scope in scopes.OrderBy(s => s.Index))
            {
                Add(start, scope.Index);
                Write(text, scope.Index, scope.Index + scope.Length, scope.Children, Styles.Contains(scope.Name) && Argb.TryParse(Styles[scope.Name].Foreground, out var own) ? own : color);
                start = scope.Index + scope.Length;
            }
            Add(start, end);

            void Add(int from, int to)
            {
                if (to > from) _pieces.Add((text[from..to], color));
            }
        }
    }
}
