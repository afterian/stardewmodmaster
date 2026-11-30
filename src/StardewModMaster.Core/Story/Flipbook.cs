using System.Text;
using System.Text.Json;
using StardewModMaster.Core.Imaging;

namespace StardewModMaster.Core.Story;

/// <summary>One recorded frame of a flipbook: when, what the event was doing, and the JPEG file it was saved to.</summary>
public sealed record FlipbookFrame(long Tick, int CommandIndex, string Command, string Line, string Sounds, long Bytes);

/// <summary>Which frames a flipbook keeps to fit its size budget.</summary>
public sealed record FlipbookPlan(IReadOnlyList<int> Kept, int Stride, double EffectiveFps, long EstimatedBytes);

/// <summary>
/// The flipbook RecordEvent writes (test API v4): one self-contained HTML page with the frames as data URIs, which
/// must stay within <see cref="MaxBytes"/> so it opens on a phone. Frames are dropped (every second one, as often as
/// needed) rather than failing.
/// </summary>
public static class Flipbook
{
    public const long MaxBytes = 15L * 1024 * 1024;
    public const int FrameWidth = 480;
    public const int MaxFrames = 2000;
    public const int JpegQuality = 75;

    /// <summary>Page bytes besides the frames (markup, script, story log), plus a little per frame.</summary>
    public const int PerFrameOverhead = 220;

    /// <summary>Base64 size of a frame of this many bytes, as a data URI.</summary>
    public static long DataUriBytes(long bytes) => 4 * ((bytes + 2) / 3) + 26;

    /// <summary>Keeps every frame if they fit, else every 2nd, 4th, ... frame until they do.</summary>
    public static FlipbookPlan Plan(IReadOnlyList<FlipbookFrame> frames, long fixedBytes, long limit = MaxBytes)
    {
        for (int stride = 1; ; stride *= 2)
        {
            var kept = Enumerable.Range(0, frames.Count).Where(i => i % stride == 0).ToList();
            long size = fixedBytes + kept.Sum(i => DataUriBytes(frames[i].Bytes) + PerFrameOverhead + frames[i].Command.Length + frames[i].Line.Length + frames[i].Sounds.Length);
            if (size <= limit || kept.Count <= 1)
                return new FlipbookPlan(kept, stride, Fps(frames, kept), size);
        }
    }

    /// <summary>Frames per second of game time (60 ticks a second) among the kept frames.</summary>
    public static double Fps(IReadOnlyList<FlipbookFrame> frames, IReadOnlyList<int> kept)
    {
        if (kept.Count < 2)
            return 0;
        double seconds = (frames[kept[^1]].Tick - frames[kept[0]].Tick) / 60.0;
        return seconds <= 0 ? 0 : Math.Round((kept.Count - 1) / seconds, 2);
    }

    /// <summary>
    /// Writes the page: play/pause, a scrubber, arrow keys step a frame, 0.5x/1x/2x timed from the frames' ticks, the
    /// command, line on screen and sounds under the frame, and a side list of commands that jumps to where each started.
    /// No outside requests.
    /// </summary>
    public static void WriteHtml(Stream output, string title, IReadOnlyList<FlipbookFrame> frames, IReadOnlyList<int> kept, Func<int, byte[]> jpeg, string storyLogJson, double fps)
    {
        using var w = new StreamWriter(output, new UTF8Encoding(false), 1 << 16, leaveOpen: true);
        string safeTitle = System.Net.WebUtility.HtmlEncode(title);
        w.Write("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>");
        w.Write(safeTitle);
        w.Write("</title><style>");
        w.Write(Css);
        w.Write("</style></head><body><header><h1>");
        w.Write(safeTitle);
        w.Write($"</h1><p class=\"meta\">{kept.Count} frames, {fps:0.##} frames a second</p></header><main><section class=\"player\"><img id=\"frame\" alt=\"frame\"><div class=\"bar\"><button id=\"play\" type=\"button\">Play</button><input id=\"scrub\" type=\"range\" min=\"0\" value=\"0\"><select id=\"speed\"><option value=\"0.5\">0.5x</option><option value=\"1\" selected>1x</option><option value=\"2\">2x</option></select></div><div class=\"info\"><div id=\"time\"></div><div id=\"cmd\"></div><div id=\"line\"></div><div id=\"sound\"></div></div></section><aside><h2>Commands</h2><ol id=\"cmds\"></ol></aside></main><script>const F=[");
        bool first = true;
        foreach (int i in kept)
        {
            var f = frames[i];
            if (!first)
                w.Write(',');
            first = false;
            w.Write("{t:");
            w.Write(f.Tick);
            w.Write(",c:");
            w.Write(f.CommandIndex);
            w.Write(",x:");
            w.Write(Js(f.Command));
            w.Write(",l:");
            w.Write(Js(f.Line));
            w.Write(",s:");
            w.Write(Js(f.Sounds));
            w.Write(",i:\"data:image/jpeg;base64,");
            w.Write(Convert.ToBase64String(jpeg(i)));
            w.Write("\"}");
        }
        w.Write("];const LOG=");
        w.Write(string.IsNullOrWhiteSpace(storyLogJson) ? "null" : storyLogJson.Replace("</", "<\\/"));
        w.Write(";");
        w.Write(Script);
        w.Write("</script></body></html>");
    }

    private static string Js(string s) => JsonSerializer.Serialize(s ?? "").Replace("</", "<\\/");

    private const string Css = ":root{--bg:#f6f3ea;--fg:#22201c;--muted:#6b665c;--line:#d8d2c4;--accent:#3d6b45}"
        + "@media (prefers-color-scheme:dark){:root{--bg:#1c1b18;--fg:#ece8dd;--muted:#a39d90;--line:#3a3832;--accent:#8fc596}}"
        + "*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:15px/1.4 system-ui,sans-serif;padding:12px 16px}"
        + "h1{font-size:18px;margin:0}h2{font-size:15px;margin:0 0 6px}.meta{color:var(--muted);margin:2px 0 10px}"
        + "main{display:flex;gap:16px;flex-wrap:wrap}.player{flex:1 1 480px;min-width:0}img{width:100%;image-rendering:pixelated;background:#000;display:block;border-radius:4px}"
        + ".bar{display:flex;gap:8px;align-items:center;margin:8px 0}.bar input{flex:1;min-width:0}button,select{font:inherit;padding:4px 10px;border:1px solid var(--line);background:transparent;color:var(--fg);border-radius:4px}"
        + ".info div{margin:2px 0;overflow-wrap:anywhere}#time{color:var(--muted)}#cmd{font-family:ui-monospace,monospace;font-size:13px}#sound{color:var(--accent)}"
        + "aside{flex:0 1 280px;min-width:0;max-height:70vh;overflow:auto}ol{margin:0;padding-left:28px;font-family:ui-monospace,monospace;font-size:12px}li{cursor:pointer;padding:2px 0;overflow-wrap:anywhere}li.on{color:var(--accent);font-weight:600}";

    private const string Script =
        "const img=document.getElementById('frame'),scrub=document.getElementById('scrub'),play=document.getElementById('play'),speed=document.getElementById('speed');"
        + "const tm=document.getElementById('time'),cmd=document.getElementById('cmd'),line=document.getElementById('line'),snd=document.getElementById('sound'),list=document.getElementById('cmds');"
        + "let i=0,timer=null;scrub.max=Math.max(0,F.length-1);"
        + "const starts=[];F.forEach((f,k)=>{if(!starts.length||starts[starts.length-1].c!==f.c)starts.push({c:f.c,x:f.x,k:k});});"
        + "starts.forEach(s=>{const li=document.createElement('li');li.value=s.c;li.textContent=s.x;li.onclick=()=>{stop();show(s.k);};s.el=li;list.appendChild(li);});"
        + "function show(k){if(!F.length)return;i=Math.max(0,Math.min(F.length-1,k));const f=F[i];img.src=f.i;scrub.value=i;"
        + "tm.textContent=((f.t-F[0].t)/60).toFixed(2)+' s, frame '+(i+1)+' of '+F.length;cmd.textContent='#'+f.c+' '+f.x;line.textContent=f.l;snd.textContent=f.s?f.s.split(',').map(x=>'\\u266A '+x).join('  '):'';"
        + "starts.forEach(s=>s.el.classList.toggle('on',s.c===f.c));}"
        + "function stop(){if(timer){clearTimeout(timer);timer=null;}play.textContent='Play';}"
        + "function step(){if(i>=F.length-1){stop();return;}const d=(F[i+1].t-F[i].t)/60*1000/parseFloat(speed.value);show(i+1);timer=setTimeout(step,Math.max(10,d));}"
        + "play.onclick=()=>{if(timer){stop();}else{if(i>=F.length-1)show(0);play.textContent='Pause';step();}};"
        + "scrub.oninput=()=>{stop();show(parseInt(scrub.value,10));};"
        + "document.addEventListener('keydown',e=>{if(e.key==='ArrowRight'){stop();show(i+1);e.preventDefault();}else if(e.key==='ArrowLeft'){stop();show(i-1);e.preventDefault();}else if(e.key===' '){play.click();e.preventDefault();}});"
        + "show(0);";

    /// <summary>
    /// A contact sheet: at most 48 frames, evenly spaced, 6 across, each captioned (time and command index) in a small
    /// pixel font.
    /// </summary>
    public static PixelImage ContactSheet(IReadOnlyList<(PixelImage Thumb, string Caption)> frames, int columns = 6, int max = 48)
    {
        var pick = Spaced(frames.Count, max).Select(i => frames[i]).ToList();
        if (pick.Count == 0)
            return PixelImage.Filled(1, 1, PixelImage.Pack(30, 30, 30));
        int tw = pick.Max(f => f.Thumb.Width), th = pick.Max(f => f.Thumb.Height);
        const int gap = 4, captionH = 9;
        int cols = Math.Min(columns, pick.Count), rows = (pick.Count + cols - 1) / cols;
        int cw = tw + gap, ch = th + captionH + gap;
        var sheet = PixelImage.Filled(cols * cw + gap, rows * ch + gap, PixelImage.Pack(30, 30, 30));
        for (int k = 0; k < pick.Count; k++)
        {
            int ox = gap + k % cols * cw, oy = gap + k / cols * ch;
            var t = pick[k].Thumb;
            for (int y = 0; y < t.Height; y++)
                Array.Copy(t.Pixels, y * t.Width, sheet.Pixels, (oy + y) * sheet.Width + ox, t.Width);
            TinyFont.Draw(sheet, ox + 1, oy + th + 2, pick[k].Caption, PixelImage.Pack(235, 230, 215));
        }
        return sheet;
    }

    /// <summary>Up to <paramref name="max"/> indices spread evenly from 0 to count - 1 (first and last included).</summary>
    public static List<int> Spaced(int count, int max)
    {
        if (count <= max)
            return Enumerable.Range(0, count).ToList();
        return Enumerable.Range(0, max).Select(k => (int)Math.Round(k * (count - 1) / (double)(max - 1))).Distinct().ToList();
    }
}

/// <summary>A 3 x 5 pixel font for captions: digits, a few letters and marks; anything else is a space.</summary>
public static class TinyFont
{
    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "111001111100111", ['3'] = "111001111001111",
        ['4'] = "101101111001001", ['5'] = "111100111001111", ['6'] = "111100111101111", ['7'] = "111001010010010",
        ['8'] = "111101111101111", ['9'] = "111101111001111", ['.'] = "000000000000010", [':'] = "000010000010000",
        ['#'] = "101111101111101", ['s'] = "000011110011110", ['-'] = "000000111000000", ['x'] = "000101010101000",
        ['/'] = "001001010100100", ['+'] = "000010111010000",
    };

    /// <summary>Draws text with its top-left at (x, y); 4 pixels a character.</summary>
    public static void Draw(PixelImage image, int x, int y, string text, uint color)
    {
        foreach (char ch in text ?? "")
        {
            if (Glyphs.TryGetValue(char.ToLowerInvariant(ch), out var g))
            {
                for (int i = 0; i < 15; i++)
                {
                    int px = x + i % 3, py = y + i / 3;
                    if (g[i] == '1' && px >= 0 && py >= 0 && px < image.Width && py < image.Height)
                        image[px, py] = color;
                }
            }
            x += 4;
        }
    }
}
