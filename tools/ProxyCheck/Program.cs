// Calls the test API through SMAPI's InterfaceProxyFactory, exactly as SMAPI hands it to a mod (see ProxyCheck.csproj).
// The mod's copy of the interfaces is the one compiled into this program (StardewModMaster.Api.*); Mod Master's own
// classes come from its DLL by reflection.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using StardewModMaster.Api;
using StardewModMaster.Core.Imaging;

const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
var smapi = typeof(StardewModdingAPI.IModHelper).Assembly;
var factoryType = smapi.GetType("StardewModdingAPI.Framework.Reflection.InterfaceProxyFactory", true)!;
object factory = Activator.CreateInstance(factoryType, true)!;
var create = factoryType.GetMethod("CreateProxy")!;
T Proxy<T>(object o) => (T)create.MakeGenericMethod(typeof(T)).Invoke(factory, new[] { o, "afterian.StardewModMaster", "afterian.ProxyCheck" })!;

var mm = Assembly.Load("StardewModMaster");
Type MmType(string name) => mm.GetType("StardewModMaster.Testing." + name, true)!;
object Make(string type, params object?[] args) => Activator.CreateInstance(MmType(type), All, null, args, null)!;
object Bare(string type) => RuntimeHelpers.GetUninitializedObject(MmType(type));

int fails = 0;
void Ok(string what, bool ok, string detail = "")
{
    Console.WriteLine((ok ? "ok   " : "FAIL ") + what + (detail.Length > 0 ? ": " + detail : ""));
    if (!ok)
        fails++;
}
void Try(string what, Action act, Func<Exception, bool>? expected = null)
{
    try
    {
        act();
        Ok(what, true);
    }
    catch (Exception e)
    {
        var inner = e is TargetInvocationException t ? t.InnerException! : e;
        bool fine = expected?.Invoke(inner) ?? false;
        Ok(what, fine, inner.GetType().Name + " " + inner.Message);
    }
}

// ---- The API object: AddScenario's callback gets an IPlayTest proxy
var context = Bare("TestContext");
MmType("TestContext").GetField("captures", All)!.SetValue(context, Activator.CreateInstance(MmType("TestContext").GetField("captures", All)!.FieldType, StringComparer.OrdinalIgnoreCase));
var registry = Make("ScenarioRegistry");
var manifest = System.Reflection.DispatchProxy.Create<StardewModdingAPI.IManifest, FakeManifest>();
var monitor = System.Reflection.DispatchProxy.Create<StardewModdingAPI.IMonitor, QuietProxy>();
var api = Proxy<IModMasterTestApi>(Make("ModMasterTestApi", manifest, registry, null, monitor));
Ok("ApiVersion through the proxy", api.ApiVersion == 5, api.ApiVersion.ToString());
Ok("Prefix through the proxy", api.Prefix == "proxycheck", api.Prefix);
IPlayTest? seen = null;
Ok("AddScenario takes a callback", api.AddScenario("look", "Looks", t => { seen = t; return Array.Empty<object?>(); }));
var added = (System.Collections.IEnumerable)MmType("ScenarioRegistry").GetProperty("Added")!.GetValue(registry)!;
var scenario = added.Cast<object>().Single();
var run = (Delegate)scenario.GetType().GetProperty("Run")!.GetValue(scenario)!;
((IEnumerable<object?>)run.DynamicInvoke(context)!).ToList();
Ok("the callback gets an IPlayTest", seen != null);

// ---- Version 5: Combat lab entries
bool fought = false, pressed = false;
Try("AddTestBoss takes a fight callback", () => api.AddTestBoss("practice-boss", "Practice Boss", () => fought = true));
Try("AddTool takes a button callback", () => api.AddTool("Proxy button", "A test button", () => pressed = true));
var fights = MmType("ModBossFights");
var entry = fights.GetMethod("For", All)!.Invoke(null, new object[] { "proxycheck:practice-boss" });
Ok("the test boss is filed under the mod's prefix", entry != null);
if (entry != null)
{
    var tuple = (System.Runtime.CompilerServices.ITuple)entry;
    ((Action)tuple[0]!)();
}
Ok("the boss's fight callback runs", fought);
var tools = (System.Collections.IEnumerable)fights.GetField("Tools", All)!.GetValue(null)!;
var tool = (System.Runtime.CompilerServices.ITuple)tools.Cast<object>().Single();
((Action)tool[2]!)();
Ok("the button's callback runs", pressed);

// ---- Render API members on IPlayTest
var t = seen!;
Ok("Captured of nothing is null through the proxy", t.Captured("nothing") == null);
Ok("CapturedFrames of nothing is 0", t.CapturedFrames("nothing") == 0);
Try("Render hands the draw callback over (a 0x0 render is refused)", () => t.Render(0, 0, _ => { }), e => e is ArgumentOutOfRangeException);
Try("Render refuses a missing callback", () => t.Render(4, 4, null!), e => e is ArgumentNullException);
Try("MatchesBaseline needs a baseline name", () => t.MatchesBaseline(t.Captured("x")!, ""), e => e is ArgumentException);

// ---- Pictures: members, pictures returned and handed back
var box = new PixelImage(8, 6);
for (int y = 1; y < 3; y++)
    for (int x = 2; x < 5; x++)
        box[x, y] = new Color(255, 0, 0).PackedValue;
var moved = box.Clone();
moved[0, 0] = new Color(0, 0, 255).PackedValue;
var a = Proxy<IRenderImage>(Make("RenderImage", box, "a", context));
var b = Proxy<IRenderImage>(Make("RenderImage", moved, "b", context));
Ok("Width, Height, Name", a.Width == 8 && a.Height == 6 && a.Name == "a");
Ok("GetPixel", a.GetPixel(3, 1) == Color.Red && a.GetPixel(-1, 0) == Color.Transparent);
Ok("GetPixels", a.GetPixels().Length == 48);
Ok("Bounds", a.Bounds() == new Rectangle(2, 1, 3, 2), a.Bounds().ToString());
Ok("Count, Coverage, Average, DistinctColors", a.Count(Color.Red) == 6 && Math.Abs(a.Coverage() - 12.5) < 0.01 && a.Average() == Color.Red && a.DistinctColors() == 2);
var crop = a.Crop(new Rectangle(2, 1, 3, 2));
Ok("Crop returns a picture", crop.Width == 3 && crop.Count(Color.Red) == 6);
Ok("Resize returns a picture", a.Resize(16, 12).Count(Color.Red) == 24);
Ok("Beside takes a picture handed back", a.Beside(b, 1).Width == 17);
var diff = b.Compare(a, 0);
Ok("Compare takes a picture handed back", diff.ChangedPixels == 1 && diff.SameSize && diff.ChangedArea == new Rectangle(0, 0, 1, 1), diff.Summary);
Ok("Compare's summary and numbers", diff.MaxDelta == 255 && diff.ChangedPercent > 2 && diff.Summary.Contains("1 of 48"));

// ---- Story and cutscene members (API version 4) on IPlayTest. There's no game here, so most of them stop with the
// game's own exception; what matters is that the call reached Mod Master's code through the proxy (a proxy that
// can't map a member fails with MissingMethodException, InvalidCastException or similar before that).
bool Reached(Exception e) => e is not (MissingMethodException or InvalidCastException or TypeLoadException or NotImplementedException or EntryPointNotFoundException)
    && (e.StackTrace ?? "").Contains("StardewModMaster.");
void Story(string what, Action act) => Try(what, act, Reached);
void Lazy(string what, Func<IEnumerable<object?>> start) => Try(what, () => start().GetEnumerator().MoveNext(), Reached);
Story("KeepProgress", () => t.KeepProgress());
Story("ProgressChanges", () => _ = t.ProgressChanges());
Story("MarkProgress", () => t.MarkProgress());
Story("ExpectProgress", () => _ = t.ExpectProgress("+mail x", ""));
Lazy("PlayEvent", () => t.PlayEvent("1", false, 60));
Lazy("Talk", () => t.Talk(null!, ""));
Story("StoryLog", () => _ = t.StoryLog());
Story("PlaceNpc", () => t.PlaceNpc(null!, null!, Vector2.Zero, 2));
Story("SetFriendship", () => t.SetFriendship(null!, 250));
Story("SetDate", () => t.SetDate("spring", 1, 1));
Lazy("SetClock", () => t.SetClock(900));
Story("SetWeather", () => t.SetWeather("rain"));
Story("RecordEvent", () => _ = t.RecordEvent("proxy", 6, 0, 0));
Story("ExportLocation", () => _ = t.ExportLocation(null!, "proxy"));

Console.WriteLine(fails == 0 ? "ALL OK" : $"{fails} FAILED");
return fails == 0 ? 0 : 1;

/// <summary>A manifest for the pretend mod: only its name and unique ID are read.</summary>
public class FakeManifest : System.Reflection.DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "get_UniqueID" => "afterian.ProxyCheck",
        "get_Name" => "Proxy check",
        _ => null,
    };
}

/// <summary>An IMonitor that drops every line.</summary>
public class QuietProxy : System.Reflection.DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod?.ReturnType == typeof(bool) ? false : null;
}
