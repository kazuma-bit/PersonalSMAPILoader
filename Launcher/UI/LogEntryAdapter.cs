using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidX.RecyclerView.Widget;
using System;
using System.Collections.Generic;

namespace Launcher.UI;

/// <summary>แถว log หนึ่งบรรทัด ใช้ RecyclerView เพื่อไม่ให้ต้องสร้าง TextView หลายพันตัวพร้อมกัน</summary>
internal sealed class LogEntryAdapter : RecyclerView.Adapter
{
    readonly Color _colorError = LauncherTheme.Parse(LauncherTheme.StatusErrorTextHex);
    readonly Color _colorWarn = LauncherTheme.Parse(LauncherTheme.WarningTextHex);
    readonly Color _colorInfo = LauncherTheme.Parse(LauncherTheme.TextPrimaryHex);
    readonly Color _colorMuted = LauncherTheme.Parse(LauncherTheme.TextSecondaryHex);
    readonly Color _colorOther = LauncherTheme.Parse(LauncherTheme.LogContinuationHex);
    readonly Color _colorAltRow = LauncherTheme.Parse(LauncherTheme.LogAltRowHex);
    readonly Color _colorAccent = LauncherTheme.Parse(LauncherTheme.AccentHex);
    readonly Color _colorHighlight = LauncherTheme.Parse(LauncherTheme.SelectedCardBackgroundHex);

    readonly List<LogEntry> _entries = new();
    readonly Dictionary<int, (SpannableString Span, List<string> Mods)> _bindCache = new();
    IReadOnlyList<string> _modNames = Array.Empty<string>();

    public override int ItemCount => _entries.Count;

    /// <summary>ชื่อม็อดที่ติดตั้งอยู่ — บรรทัดที่มีชื่อเหล่านี้จะถูก highlight และกดได้</summary>
    public Action<string> OnModClick { get; set; }

    public void SetModNames(IReadOnlyList<string> names)
    {
        // ชื่อยาวก่อน: กันชื่อสั้นที่เป็น prefix ของชื่อยาวแย่ง match (เช่น "Mod A" ใน "Mod ABC")
        var sorted = new List<string>(names);
        sorted.Sort((a, b) => b.Length.CompareTo(a.Length));
        _modNames = sorted;
        _bindCache.Clear();
    }

    public void Submit(IEnumerable<LogEntry> entries)
    {
        _entries.Clear();
        _entries.AddRange(entries);
        _bindCache.Clear();
        NotifyDataSetChanged();
    }

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
    {
        var context = parent.Context;

        var text = new LineTextView(context);
        text.SetTextSize(ComplexUnitType.Sp, 11);
        text.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
        text.SetLineSpacing(0, 1.02f);
        text.SetIncludeFontPadding(false);
        text.SetTextIsSelectable(false);
        text.SetPadding(
            UI.Dp(context, 16), UI.Dp(context, 1),
            UI.Dp(context, 16), UI.Dp(context, 1));
        // กดทั้งบรรทัดได้เมื่อมีชื่อม็อด
        text.Clickable = true;
        text.Click += (s, e) => OnLineClicked(text);

        return new LineHolder(text);
    }

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        var line = _entries[position];
        var lineHolder = (LineHolder)holder;
        if (!_bindCache.TryGetValue(position, out var cached))
        {
            var span = BuildLineWithModLinks(line.Text, out var foundMods);
            cached = (span, foundMods);
            _bindCache[position] = cached;
        }

        if (cached.Span is not null)
            lineHolder.Text.SetText(cached.Span, TextView.BufferType.Spannable);
        else
            lineHolder.Text.Text = line.Text;
        lineHolder.Text.SetTextColor(ColorFor(line.Level));
        lineHolder.Text.Mods = cached.Mods;
        // แถวเว้นแถวพื้นอ่อน ๆ เพื่อให้อ่านง่ายว่าแต่ละบรรทัดแยกกัน
        lineHolder.Text.SetBackgroundColor(position % 2 == 0 ? Color.Transparent : _colorAltRow);
    }

    /// <summary>
    /// 1 mod = วาปไปเลย; มากกว่า 1 = เปิด anchored popup ให้เลือก
    /// </summary>
    void OnLineClicked(LineTextView text)
    {
        var line = text.Mods;
        if (OnModClick is null || line is null || line.Count == 0)
            return;

        if (line.Count == 1)
        {
            OnModClick(line[0]);
            return;
        }

        var menu = new AnchoredMenu(text.Context!);
        foreach (var name in line)
        {
            string modName = name; // capture ต่อ loop รอบ
            menu.AddItem(Resource.Drawable.ic_nav_mods, "Mod: " + modName, null,
                () => OnModClick(modName));
        }
        menu.Show(text);
    }

    /// <summary>highlight ชื่อม็อดในบรรทัด; คืนรายชื่อที่เจอ (เรียงตามตำแหน่งในบรรทัด) ทาง out</summary>
    SpannableString BuildLineWithModLinks(string text, out List<string> mods)
    {
        mods = null;
        if (_modNames.Count == 0 || OnModClick is null)
            return null;

        bool[] covered = null;
        List<(int Start, string Name)> matches = null;

        foreach (var name in _modNames)
        {
            if (string.IsNullOrEmpty(name))
                continue;

            int index = 0;
            while ((index = text.IndexOf(name, index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                int end = index + name.Length;
                covered ??= new bool[text.Length];

                bool overlap = false;
                for (int i = index; i < end; i++)
                {
                    if (!covered[i])
                        continue;
                    overlap = true;
                    break;
                }

                if (overlap)
                {
                    index = end;
                    continue;
                }

                for (int i = index; i < end; i++)
                    covered[i] = true;

                matches ??= new List<(int Start, string Name)>();
                matches.Add((index, name));
                index = end;
            }
        }

        if (matches is null || matches.Count == 0)
            return null;

        matches.Sort((a, b) => a.Start.CompareTo(b.Start));

        var span = new SpannableString(text);
        mods = new List<string>(matches.Count);

        foreach (var (start, name) in matches)
        {
            int end = start + name.Length;
            span.SetSpan(new ForegroundColorSpan(_colorAccent), start, end, SpanTypes.ExclusiveExclusive);
            span.SetSpan(new BackgroundColorSpan(_colorHighlight), start, end, SpanTypes.ExclusiveExclusive);
            span.SetSpan(new StyleSpan(TypefaceStyle.Bold), start, end, SpanTypes.ExclusiveExclusive);

            // ชื่อเดียวกันโผล่หลายที่ในบรรทัดเดียว: แสดงใน popup ครั้งเดียว
            if (!mods.Contains(name))
                mods.Add(name);
        }

        return span;
    }

    Color ColorFor(LogEntry.Kind level) => level switch
    {
        LogEntry.Kind.Error => _colorError,
        LogEntry.Kind.Warn => _colorWarn,
        LogEntry.Kind.Info => _colorInfo,
        LogEntry.Kind.Debug => _colorMuted,
        LogEntry.Kind.Trace => _colorMuted,
        _ => _colorOther,
    };

    /// <summary>TextView ที่พกชื่อม็อดของบรรทัดนี้ไว้ (ใช้แทน View.Tag ที่ไม่รอดข้าม binding)</summary>
    sealed class LineTextView : TextView
    {
        public List<string> Mods { get; set; }

        public LineTextView(Context context) : base(context) { }
    }

    sealed class LineHolder : RecyclerView.ViewHolder
    {
        public LineTextView Text { get; }

        public LineHolder(LineTextView text) : base(text) => Text = text;
    }
}
