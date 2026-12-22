using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Mcp;
using CodeWalker.Studio;

static class P
{
    static int fails = 0;
    static readonly JsonShim json = new JsonShim();
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static bool WaitFor(Func<bool> c, int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (c()) return true; Thread.Sleep(50); } return c(); }

    static int port;
    class Reply { public bool IsError; public string Text; public Dictionary<string, object> Json; public int Tools; public List<string> ToolNames = new List<string>(); }

    static Reply Call(string tool, Dictionary<string, object> args = null)
    {
        var body = json.Serialize(new Dictionary<string, object> {
            { "jsonrpc", "2.0" }, { "id", 1 }, { "method", tool == null ? "tools/list" : "tools/call" },
            { "params", tool == null ? new Dictionary<string, object>() : new Dictionary<string, object> { { "name", tool }, { "arguments", args ?? new Dictionary<string, object>() } } } });
        using (var wc = new WebClient())
        {
            wc.Headers[HttpRequestHeader.ContentType] = "application/json";
            wc.Encoding = Encoding.UTF8;
            var text = wc.UploadString("http://127.0.0.1:" + port + "/mcp", body);
            var msg = (Dictionary<string, object>)json.DeserializeObject(text);
            var result = (Dictionary<string, object>)msg["result"];
            var r = new Reply();
            if (tool == null)
            {
                foreach (Dictionary<string, object> t in (IEnumerable)result["tools"]) r.ToolNames.Add((string)t["name"]);
                return r;
            }
            r.IsError = result.ContainsKey("isError") && (bool)result["isError"];
            var content = ((IEnumerable)result["content"]).Cast<Dictionary<string, object>>().First();
            r.Text = (string)content["text"];
            try { r.Json = json.DeserializeObject(r.Text) as Dictionary<string, object>; } catch { }
            return r;
        }
    }

    static Dictionary<string, object> Args(params object[] kv)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return d;
    }

    static int Diff(Bitmap a, Bitmap b)
    {
        int n = 0;
        for (int y = 0; y < a.Height; y += 2) for (int x = 0; x < a.Width; x += 2)
            { var p = a.GetPixel(x, y); var q = b.GetPixel(x, y); if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 45) n++; }
        return n;
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        gfc.Init(s => { }, s => { });
        bool pump = true;
        var pumper = new Thread(() => { while (pump) { gfc.ContentThreadProc(); Thread.Sleep(1); } }); pumper.IsBackground = true; pumper.Start();
        var loop = new DataLoop("t13", 4);
        var f = new StudioForm(gfc, loop);
        bool opened = false;

        var mcp = new McpServer();
        var rnd = new Random();
        string err = null;
        for (int tries = 0; tries < 20; tries++)
        {
            port = 20000 + rnd.Next(20000);
            if (mcp.Start(port, out err)) break;
        }
        StudioMcp.Register(mcp, () => opened ? f : null, () => { opened = true; return f; }, fn => f.Invoke(fn));

        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                Thread.Sleep(3500);
                var list = Call(null).ToolNames;
                Check("tools-registered", new[] { "studio_state", "studio_select_vehicle", "studio_set", "studio_open" }.All(list.Contains), string.Join(",", list));

                var st = Call("studio_state");
                Check("closed-state-says-so", !st.IsError && st.Json != null && st.Json.ContainsKey("open") && (bool)st.Json["open"] == false, st.Text);
                var noWin = Call("studio_set", Args("key", "primary", "value", "12"));
                Check("set-without-window-is-an-error", noWin.IsError, noWin.Text);

                var op = Call("studio_open");
                Check("open-returns-state", !op.IsError && (bool)op.Json["open"] == true, op.Text);

                WaitFor(() => f.Catalog.Ready, 30000);
                var sel = Call("studio_select_vehicle", Args("name", "adder"));
                Check("select-ok", !sel.IsError, sel.Text);
                Check("select-waits-for-the-load", sel.Json != null && (string)sel.Json["vehicleLoaded"] == "adder", sel.Text);
                st = Call("studio_state");
                Check("state-vehicle", (string)st.Json["vehicle"] == "adder", (string)st.Json["vehicle"]);
                Check("state-catalog-count", Convert.ToInt32(st.Json["catalogCount"]) > 100, st.Json["catalogCount"].ToString());
                Check("state-has-version", st.Json.ContainsKey("version") && st.Json.ContainsKey("primary") && st.Json.ContainsKey("renderMode"), "");

                Thread.Sleep(2500);
                var before = f.Renderer.DXMan.CaptureNextFrame(); before.Wait(15000);
                var set = Call("studio_set", Args("key", "primary", "value", "12"));
                Check("set-ok", !set.IsError && Convert.ToInt32(set.Json["primary"]) == 12, set.Text);
                Thread.Sleep(900);
                var after = f.Renderer.DXMan.CaptureNextFrame(); after.Wait(15000);
                int d = Diff(before.Result, after.Result);
                Check("set-changes-picture", d > 1000, d + " px");
                Check("state-echoes", Convert.ToInt32(Call("studio_state").Json["primary"]) == 12);

                var bad = Call("studio_set", Args("key", "primary", "value", "zz"));
                Check("bad-value-is-an-error", bad.IsError && bad.Text.Contains("zz"), bad.Text);
                Check("bad-value-changes-nothing", Convert.ToInt32(Call("studio_state").Json["primary"]) == 12);
                var badKey = Call("studio_set", Args("key", "nosuchkey", "value", "1"));
                Check("bad-key-is-an-error", badKey.IsError, badKey.Text);

                var mode = Call("studio_set", Args("key", "mode", "value", "Wireframe"));
                Check("mode-set", !mode.IsError && (string)mode.Json["renderMode"] == "Wireframe", mode.Text);
                Check("mode-reaches-renderer", WaitFor(() => f.Renderer.shaders.wireframe, 3000));
                Call("studio_set", Args("key", "mode", "value", "Rendered"));

                int version = Convert.ToInt32(Call("studio_state").Json["version"]);
                var unk = Call("studio_select_vehicle", Args("name", "nosuchcar"));
                Check("unknown-vehicle-is-an-error", unk.IsError && unk.Text.Contains("nosuchcar"), unk.Text);
                var st2 = Call("studio_state");
                Check("unknown-vehicle-keeps-everything", (string)st2.Json["vehicle"] == "adder" && (string)st2.Json["vehicleLoaded"] == "adder" && Convert.ToInt32(st2.Json["primary"]) == 12, st2.Text);
                var missing = Call("studio_select_vehicle", new Dictionary<string, object>());
                Check("missing-name-is-an-error", missing.IsError, missing.Text);
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        Application.Run(f);
        mcp.Stop();
        pump = false; loop.Dispose();
        return fails;
    }
}

//what System.Web's JavaScriptSerializer gave on .NET Framework: objects as Dictionary<string, object>, arrays as object[]
class JsonShim
{
    public string Serialize(object o) { return JsonSerializer.Serialize(o); }
    public object DeserializeObject(string text) { using (var d = JsonDocument.Parse(text)) return Conv(d.RootElement); }
    static object Conv(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object: var d = new Dictionary<string, object>(); foreach (var p in e.EnumerateObject()) d[p.Name] = Conv(p.Value); return d;
            case JsonValueKind.Array: var l = new List<object>(); foreach (var v in e.EnumerateArray()) l.Add(Conv(v)); return l.ToArray();
            case JsonValueKind.String: return e.GetString();
            case JsonValueKind.Number: if (e.TryGetInt32(out var i)) return i; return e.GetDecimal();
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            default: return null;
        }
    }
}
