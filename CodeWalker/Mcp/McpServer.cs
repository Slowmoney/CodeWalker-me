using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodeWalker.Mcp
{
    //Minimal MCP (Model Context Protocol) server over "streamable HTTP" (POST, JSON responses only).
    //Generic: knows nothing about CodeWalker, tools are registered by the host.
    //
    //Security (there is deliberately no token): listens on loopback only, rejects any request that carries an
    //Origin header (browsers send one on cross-site requests, MCP clients don't) and any request whose Host header
    //is not a loopback name (DNS rebinding).

    public class McpContent
    {
        public string Type;
        public string Text;
        public string Data;
        public string MimeType;

        public static McpContent FromText(string text) { return new McpContent { Type = "text", Text = text }; }
        public static McpContent FromImage(byte[] bytes, string mime) { return new McpContent { Type = "image", Data = Convert.ToBase64String(bytes), MimeType = mime }; }

        internal Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object>();
            d["type"] = Type;
            if (Type == "text") d["text"] = Text ?? "";
            else { d["data"] = Data; d["mimeType"] = MimeType; }
            return d;
        }
    }

    public class McpToolResult
    {
        public List<McpContent> Content = new List<McpContent>();
        public bool IsError;

        public static McpToolResult FromText(string text) { var r = new McpToolResult(); r.Content.Add(McpContent.FromText(text)); return r; }
        public static McpToolResult Error(string text) { var r = FromText(text); r.IsError = true; return r; }
        public static McpToolResult FromJson(object o)
        {
            return FromText(new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 }.Serialize(o));
        }
        public McpToolResult Add(McpContent c) { Content.Add(c); return this; }
    }

    public class McpArgs
    {
        private readonly Dictionary<string, object> d;
        public McpArgs(Dictionary<string, object> args) { d = args ?? new Dictionary<string, object>(); }

        public bool Has(string name) { object v; return d.TryGetValue(name, out v) && (v != null); }
        public string GetString(string name, string def = null)
        {
            object v;
            if (d.TryGetValue(name, out v) && (v != null)) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return def;
        }
        public double? GetDouble(string name)
        {
            object v;
            if (d.TryGetValue(name, out v) && (v != null))
            {
                try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { }
                double r;
                if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out r)) return r;
            }
            return null;
        }
        public int GetInt(string name, int def)
        {
            var v = GetDouble(name);
            return v.HasValue ? (int)v.Value : def;
        }
        public bool? GetBool(string name)
        {
            object v;
            if (d.TryGetValue(name, out v) && (v != null))
            {
                if (v is bool) return (bool)v;
                var s = Convert.ToString(v, CultureInfo.InvariantCulture).ToLowerInvariant();
                if (s == "true" || s == "1" || s == "yes" || s == "on") return true;
                if (s == "false" || s == "0" || s == "no" || s == "off") return false;
            }
            return null;
        }
        public List<string> GetStringList(string name)
        {
            object v;
            var res = new List<string>();
            if (d.TryGetValue(name, out v) && (v != null))
            {
                var en = v as IEnumerable;
                if ((en != null) && !(v is string))
                {
                    foreach (var o in en) if (o != null) res.Add(Convert.ToString(o, CultureInfo.InvariantCulture));
                }
                else res.Add(Convert.ToString(v, CultureInfo.InvariantCulture));
            }
            return res;
        }
    }

    public class McpTool
    {
        public string Name;
        public string Description;
        public Dictionary<string, object> InputSchema;
        public Func<McpArgs, McpToolResult> Handler;
    }

    public static class McpSchema
    {
        public static Dictionary<string, object> Prop(string type, string description)
        {
            return new Dictionary<string, object> { { "type", type }, { "description", description } };
        }
        public static Dictionary<string, object> Obj(Dictionary<string, object> props = null, params string[] required)
        {
            var d = new Dictionary<string, object>();
            d["type"] = "object";
            d["properties"] = props ?? new Dictionary<string, object>();
            if ((required != null) && (required.Length > 0)) d["required"] = new List<object>(required);
            return d;
        }
    }


    public class McpServer
    {
        public string ServerName = "codewalker";
        public string ServerVersion = "1.0";
        public string Instructions = "";
        public Action<string> Log;

        public bool IsRunning { get; private set; }
        public int Port { get; private set; }

        private HttpListener listener;
        private Thread loopThread;
        private readonly Dictionary<string, McpTool> tools = new Dictionary<string, McpTool>();
        private readonly List<string> toolOrder = new List<string>();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };

        private static readonly string[] supportedVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };


        public void AddTool(string name, string description, Dictionary<string, object> schema, Func<McpArgs, McpToolResult> handler)
        {
            tools[name] = new McpTool { Name = name, Description = description, InputSchema = schema ?? McpSchema.Obj(), Handler = handler };
            if (!toolOrder.Contains(name)) toolOrder.Add(name);
        }


        public bool Start(int port, out string error)
        {
            error = null;
            if (IsRunning) return true;
            try
            {
                listener = new HttpListener();
                listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
                listener.Prefixes.Add("http://localhost:" + port + "/");
                listener.Start();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                try { listener?.Close(); } catch { }
                listener = null;
                return false;
            }
            Port = port;
            IsRunning = true;
            loopThread = new Thread(AcceptLoop) { IsBackground = true, Name = "MCP listener" };
            loopThread.Start();
            Log?.Invoke("MCP server listening on http://127.0.0.1:" + port + "/mcp");
            return true;
        }

        public void Stop()
        {
            IsRunning = false;
            try { listener?.Close(); } catch { }
            listener = null;
        }


        private void AcceptLoop()
        {
            var l = listener;
            while (IsRunning && (l != null))
            {
                HttpListenerContext ctx = null;
                try { ctx = l.GetContext(); }
                catch { break; } //listener closed
                ThreadPool.QueueUserWorkItem(_ => { try { HandleContext(ctx); } catch (Exception ex) { Log?.Invoke("MCP request failed: " + ex.Message); try { ctx.Response.Abort(); } catch { } } });
            }
            IsRunning = false;
        }


        private static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            var h = host;
            int c = h.LastIndexOf(':');
            if ((c > 0) && (h.IndexOf(']') < c)) h = h.Substring(0, c);
            h = h.ToLowerInvariant();
            return (h == "127.0.0.1") || (h == "localhost");
        }

        private void HandleContext(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var resp = ctx.Response;

            if (!string.IsNullOrEmpty(req.Headers["Origin"]) || !IsLoopbackHost(req.Headers["Host"]))
            {
                Respond(resp, 403, "forbidden");
                return;
            }
            var path = req.Url.AbsolutePath.TrimEnd('/');
            if ((path != "/mcp") && (path != ""))
            {
                Respond(resp, 404, "not found");
                return;
            }
            if (req.HttpMethod == "DELETE") { Respond(resp, 200, ""); return; }
            if (req.HttpMethod != "POST")
            {
                resp.AddHeader("Allow", "POST, DELETE");
                Respond(resp, 405, "method not allowed");
                return;
            }

            string body;
            using (var sr = new StreamReader(req.InputStream, Encoding.UTF8))
            {
                body = sr.ReadToEnd();
            }

            object msg;
            try { msg = json.DeserializeObject(body); }
            catch
            {
                RespondJson(resp, 400, ErrorResponse(null, -32700, "Parse error"));
                return;
            }

            var batch = (msg is IEnumerable) && !(msg is IDictionary) && !(msg is string);
            var replies = new List<object>();
            if (batch)
            {
                foreach (var m in (IEnumerable)msg)
                {
                    var r = HandleMessage(m as Dictionary<string, object>);
                    if (r != null) replies.Add(r);
                }
            }
            else
            {
                var r = HandleMessage(msg as Dictionary<string, object>);
                if (r != null) replies.Add(r);
            }

            if (replies.Count == 0)
            {
                resp.StatusCode = 202;
                resp.ContentLength64 = 0;
                resp.Close();
                return;
            }
            RespondJson(resp, 200, batch ? (object)replies : replies[0]);
        }


        private Dictionary<string, object> HandleMessage(Dictionary<string, object> m)
        {
            if (m == null) return ErrorResponse(null, -32600, "Invalid Request");
            object id = null;
            bool hasId = m.TryGetValue("id", out id) && (id != null);
            object methodObj;
            if (!m.TryGetValue("method", out methodObj)) return null; //a response from the client: ignore
            var method = Convert.ToString(methodObj);
            object pobj;
            m.TryGetValue("params", out pobj);
            var p = pobj as Dictionary<string, object>;

            if (!hasId) return null; //notification (e.g. notifications/initialized)

            try
            {
                switch (method)
                {
                    case "initialize":
                        {
                            var cv = (p != null) && p.ContainsKey("protocolVersion") ? Convert.ToString(p["protocolVersion"]) : null;
                            var ver = Array.IndexOf(supportedVersions, cv) >= 0 ? cv : supportedVersions[0];
                            var result = new Dictionary<string, object>();
                            result["protocolVersion"] = ver;
                            result["capabilities"] = new Dictionary<string, object> { { "tools", new Dictionary<string, object> { { "listChanged", false } } } };
                            result["serverInfo"] = new Dictionary<string, object> { { "name", ServerName }, { "version", ServerVersion } };
                            if (!string.IsNullOrEmpty(Instructions)) result["instructions"] = Instructions;
                            return OkResponse(id, result);
                        }
                    case "ping":
                        return OkResponse(id, new Dictionary<string, object>());
                    case "tools/list":
                        {
                            var list = new List<object>();
                            foreach (var n in toolOrder)
                            {
                                var t = tools[n];
                                list.Add(new Dictionary<string, object> { { "name", t.Name }, { "description", t.Description }, { "inputSchema", t.InputSchema } });
                            }
                            return OkResponse(id, new Dictionary<string, object> { { "tools", list } });
                        }
                    case "tools/call":
                        {
                            var name = (p != null) && p.ContainsKey("name") ? Convert.ToString(p["name"]) : null;
                            McpTool tool;
                            if ((name == null) || !tools.TryGetValue(name, out tool))
                            {
                                return ErrorResponse(id, -32602, "Unknown tool: " + name);
                            }
                            Dictionary<string, object> args = null;
                            if ((p != null) && p.ContainsKey("arguments")) args = p["arguments"] as Dictionary<string, object>;
                            McpToolResult tr;
                            try
                            {
                                tr = tool.Handler(new McpArgs(args));
                            }
                            catch (Exception ex)
                            {
                                var inner = ex;
                                while (inner.InnerException != null) inner = inner.InnerException;
                                Log?.Invoke("MCP tool " + name + " failed: " + inner);
                                tr = McpToolResult.Error(inner.GetType().Name + ": " + inner.Message);
                            }
                            var content = new List<object>();
                            foreach (var c in tr.Content) content.Add(c.ToJson());
                            var res = new Dictionary<string, object> { { "content", content } };
                            if (tr.IsError) res["isError"] = true;
                            return OkResponse(id, res);
                        }
                    default:
                        return ErrorResponse(id, -32601, "Method not found: " + method);
                }
            }
            catch (Exception ex)
            {
                return ErrorResponse(id, -32603, ex.Message);
            }
        }


        private static Dictionary<string, object> OkResponse(object id, object result)
        {
            return new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "result", result } };
        }
        private static Dictionary<string, object> ErrorResponse(object id, int code, string message)
        {
            return new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "error", new Dictionary<string, object> { { "code", code }, { "message", message } } } };
        }

        private void RespondJson(HttpListenerResponse resp, int status, object o)
        {
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(o));
            resp.StatusCode = status;
            resp.ContentType = "application/json; charset=utf-8";
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.Close();
        }
        private static void Respond(HttpListenerResponse resp, int status, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? "");
            resp.StatusCode = status;
            resp.ContentType = "text/plain; charset=utf-8";
            resp.ContentLength64 = bytes.Length;
            if (bytes.Length > 0) resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.Close();
        }
    }
}
