using System.Globalization;

namespace XiaoQiangPet.Services;

// Reading state is transient; only confirmed story choices reach the save model.
public sealed class SceneDialogue
{
    private string[] _pages = [];
    public string Speaker { get; private set; } = "";
    public int Page { get; private set; }
    public int Count => _pages.Length;
    public bool IsOpen => Count > 0;
    public bool AtEnd => IsOpen && Page == Count - 1;
    public string Text => IsOpen ? _pages[Page] : "";
    public int Revision { get; private set; }
    public void Open(string speaker, string text)
    {
        Speaker = speaker; Page = 0; Revision++;
        var pages = new List<string>();
        var chunk = "";
        var elements = StringInfo.GetTextElementEnumerator(text);
        var length = 0;
        while (elements.MoveNext()) {
            var element = elements.GetTextElement();
            if (element == "\r") continue;
            chunk += element; length++;
            if (length >= 64 || length >= 24 && element is "。" or "！" or "？" or "\n") {
                if (!string.IsNullOrWhiteSpace(chunk)) pages.Add(chunk.Trim());
                chunk = ""; length = 0;
            }
        }
        if (!string.IsNullOrWhiteSpace(chunk)) pages.Add(chunk.Trim());
        _pages = pages.ToArray();
    }
    public bool Next()
    {
        if (!IsOpen || AtEnd) return false;
        Page++; return true;
    }
    public bool Close(int revision)
    {
        if (!AtEnd || revision != Revision) return false;
        _pages = []; Revision++; return true;
    }
    public void Clear() { _pages = []; Page = 0; Revision++; }
}
