using OnyxBeam;
using System.Web.Script.Serialization;

int count = 0;
void Check(string name, bool condition)
{
    count++;
    if (!condition) throw new InvalidOperationException("FAILED: " + name);
    Console.WriteLine("PASS: " + name);
}

var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
var model = new Dictionary<string, object>
{
    ["t"] = "search",
    ["q"] = "GitHub — بريد",
    ["id"] = 17,
    ["ok"] = true,
    ["items"] = new object[] { new Dictionary<string, object> { ["a"] = "acct-1", ["n"] = "GitHub" } }
};
string text = json.Serialize(model);
var parsed = json.DeserializeObject(text) as Dictionary<string, object>;
Check("JSON dictionary and nested-array round trip", parsed != null && parsed["id"] is int id && id == 17);
Check("Arabic/Unicode values survive round trip", parsed != null && (string)parsed["q"] == "GitHub — بريد");
Check("Boolean JSON value survives round trip", parsed != null && parsed["ok"] is bool ok && ok);
Check("Nested object remains compatible with protocol dictionaries", parsed != null && parsed["items"] is List<object> rows && rows.Count == 1 && rows[0] is Dictionary<string, object>);
Check("Legacy MaxJsonLength call site compiles", json.MaxJsonLength == int.MaxValue);
Check("Ctrl+Alt+O hotkey parses", HotkeyService.TryParse("Ctrl+Alt+O", out uint mods, out uint key) && mods == (Native.MOD_CONTROL | Native.MOD_ALT) && key == (uint)'O');
Check("Win+Shift+F12 hotkey parses", HotkeyService.TryParse("Win+Shift+F12", out uint mods2, out uint key2) && mods2 == (Native.MOD_WIN | Native.MOD_SHIFT) && key2 == (uint)System.Windows.Forms.Keys.F12);
Check("Hotkey without modifier is rejected", !HotkeyService.TryParse("O", out _, out _));
Check("Hotkey with multiple non-modifier keys is rejected", !HotkeyService.TryParse("Ctrl+O+Q", out _, out _));
Console.WriteLine($"All {count} modern core checks passed.");
