using System.Collections;
using System.Globalization;
using System.Text;

namespace App;

/// <summary>In-memory virtual filesystem with directories and plain-text files.</summary>
public class VFS
{
    public Dictionary<string, string> Files = new()
    {
        ["/etc/hello.txt"] = "Hello from toy OS!\n",
        ["/etc/motd"] = "Welcome to ToyOS\n"
    };
    public HashSet<string> Dirs = new() { "/", "/etc", "/bin", "/home", "/tmp", "/proc" };

    public static string Norm(string path)
    {
        if (!path.StartsWith('/')) path = "/" + path;
        if (path.Length > 1 && path.EndsWith('/')) path = path[..^1];
        return path;
    }

    private static string ParentOf(string path)
    {
        var parts = path.Trim('/').Split('/');
        return parts.Length <= 1 ? "/" : "/" + string.Join("/", parts[..^1]);
    }

    public void Mkdir(string path) => Dirs.Add(Norm(path));

    public List<string> Ls(string path = "/")
    {
        path = Norm(path);
        var outList = new List<string>();
        string prefix = path.TrimEnd('/') + "/";
        foreach (var d in Dirs.OrderBy(x => x, StringComparer.Ordinal))
        {
            if (d != path && d.StartsWith(prefix, StringComparison.Ordinal) &&
                !d[prefix.Length..].Contains('/'))
                outList.Add(d.Split('/')[^1] + "/");
        }
        foreach (var f in Files.Keys.OrderBy(x => x, StringComparer.Ordinal))
        {
            if (ParentOf(f) == path)
                outList.Add(f.Split('/')[^1]);
        }
        return outList;
    }

    public string Read(string path) => Files.GetValueOrDefault(Norm(path));

    public int Write(string path, string data)
    {
        path = Norm(path);
        string parent = ParentOf(path);
        if (!Dirs.Contains(parent)) throw new FileNotFoundException(parent);
        Files[path] = data;
        return data.Length;
    }

    public bool Rm(string path) => Files.Remove(Norm(path));

    public bool Exists(string path)
    {
        path = Norm(path);
        return Files.ContainsKey(path) || Dirs.Contains(path);
    }
}

/// <summary>Unbounded FIFO message channel between simulated processes.</summary>
public class Pipe
{
    private readonly Queue<string> _buf = new();
    public bool Closed;
    public void Write(string data) => _buf.Enqueue(data);
    public string Read() => _buf.Count > 0 ? _buf.Dequeue() : null;
}

public class Process
{
    private static int _nextPid = 1;
    public int Pid { get; }
    public int Ppid { get; }
    public string Name;
    public Action<Kernel, Process> Fn;
    public int Priority;
    public string State = "READY";
    public int? ExitCode;
    public Dictionary<int, object> Fd = new();
    public Dictionary<string, object> Memory = new();

    public Process(string name, Action<Kernel, Process> fn, int priority, Process parent)
    {
        Pid = _nextPid++;
        Ppid = parent?.Pid ?? 0;
        Name = name;
        Fn = fn;
        Priority = priority;
    }
}

/// <summary>Cooperative priority scheduler, syscall dispatcher and process table.</summary>
public class Kernel
{
    public VFS Vfs = new();
    public List<Process> Procs = new();
    public List<Process> Ready = new();
    public int Clock;
    public List<string> Log = new();
    public Process Current;
    public int NextFd = 3;

    public Process Spawn(string name, Action<Kernel, Process> fn, int priority = 0)
    {
        var p = new Process(name, fn, priority, Current);
        Procs.Add(p);
        Ready.Add(p);
        Log.Add($"[boot] spawn pid={p.Pid} ppid={p.Ppid} name={name} prio={priority}");
        return p;
    }

    private static string FormatValue(object v) => v is int or long
        ? Convert.ToString(v, CultureInfo.InvariantCulture)
        : v == null ? "None" : v is bool b ? (b ? "True" : "False") : v.ToString();

    /// <summary>Python-style repr for strings, numbers, lists and tuples (used in syscall logs).</summary>
    public static string PyRepr(object obj)
    {
        if (obj == null) return "None";
        if (obj is bool b) return b ? "True" : "False";
        if (obj is int or long or double or float)
        {
            string s = obj is double d
                ? d.ToString("R", CultureInfo.InvariantCulture)
                : Convert.ToString(obj, CultureInfo.InvariantCulture);
            if (obj is double || obj is float)
            {
                if (!s.Contains('.') && !s.Contains('E') && !s.Contains('e')) s += ".0";
            }
            return s;
        }
        if (obj is string s2)
        {
            char quote = s2.Contains('\'') && !s2.Contains('"') ? '"' : '\'';
            var sb = new StringBuilder().Append(quote);
            foreach (char ch in s2)
            {
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch == quote) sb.Append('\\');
                        sb.Append(ch);
                        break;
                }
            }
            return sb.Append(quote).ToString();
        }
        if (obj is object[] tuple)
            return "(" + string.Join(", ", tuple.Select(PyRepr)) + (tuple.Length == 1 ? "," : "") + ")";
        if (obj is IEnumerable seq)
        {
            var items = new List<string>();
            foreach (var item in seq) items.Add(PyRepr(item));
            return "[" + string.Join(", ", items) + "]";
        }
        return obj.ToString();
    }

    public object Syscall(string name, params object[] args)
    {
        var p = Current;
        switch (name)
        {
            case "write":
            {
                string path = (string)args[0], data = (string)args[1];
                int n = Vfs.Write(path, data);
                Log.Add($"[sys] pid={p.Pid} write({PyRepr(path)},{data.Length}B)");
                return n;
            }
            case "read":
            {
                string path = (string)args[0];
                string data = Vfs.Read(path);
                Log.Add($"[sys] pid={p.Pid} read({PyRepr(path)})->{(data == null ? "None" : data.Length + "B")}");
                return data;
            }
            case "ls":
            {
                string path = args.Length > 0 ? (string)args[0] : "/";
                var res = Vfs.Ls(path);
                Log.Add($"[sys] pid={p.Pid} ls({PyRepr(path)})->{PyRepr(res)}");
                return res;
            }
            case "mkdir":
            {
                string path = (string)args[0];
                Vfs.Mkdir(path);
                Log.Add($"[sys] pid={p.Pid} mkdir({PyRepr(path)})");
                return 0;
            }
            case "rm":
            {
                string path = (string)args[0];
                bool ok = Vfs.Rm(path);
                Log.Add($"[sys] pid={p.Pid} rm({PyRepr(path)})->{PyRepr(ok)}");
                return ok;
            }
            case "spawn":
                return Spawn((string)args[0], (Action<Kernel, Process>)args[1], args.Length > 2 ? (int)args[2] : 0);
            case "getpid":
                return p.Pid;
            case "ps":
                return Procs.Select(x => (object)new object[] { x.Pid, x.Ppid, x.Name, x.State, x.Priority }).ToList();
            case "log":
                Log.Add($"[proc {p.Pid}] {args[0]}");
                return null;
            default:
                throw new ArgumentException($"Unknown syscall: {name}");
        }
    }

    public void Run(int maxTicks = 1000)
    {
        int ticks = 0;
        while (Ready.Count > 0 && ticks < maxTicks)
        {
            int bestIdx = 0;
            for (int i = 1; i < Ready.Count; i++)
                if (Ready[i].Priority > Ready[bestIdx].Priority) bestIdx = i;
            var rot = Ready.Skip(bestIdx).Concat(Ready.Take(bestIdx)).ToList();
            Ready.Clear();
            Ready.AddRange(rot);

            var p = Ready[0];
            Ready.RemoveAt(0);
            Current = p;
            p.State = "RUNNING";
            Log.Add($"[sched] run pid={p.Pid} ({p.Name})");
            try
            {
                p.Fn(this, p);
                p.State = "EXITED";
                p.ExitCode = 0;
                Log.Add($"[exit] pid={p.Pid} code=0");
            }
            catch (Exception e)
            {
                p.State = "EXITED";
                p.ExitCode = 1;
                Log.Add($"[exit] pid={p.Pid} err={FormatValue(e.GetType().Name + ": " + e.Message)}");
            }
            Clock++;
            ticks++;
        }
        Current = null;
    }
}

public static class DemoServices
{
    public static void Init(Kernel k, Process p)
    {
        k.Syscall("mkdir", "/home/user");
        k.Syscall("write", "/home/user/hello.txt", $"hello from pid {p.Pid}\n");
        string motd = (string)k.Syscall("read", "/etc/motd");
        k.Syscall("write", "/home/user/motd_copy.txt", motd);
        foreach (string name in new[] { "alpha", "beta", "gamma" })
            k.Syscall("write", $"/tmp/{name}.txt", $"data-{name}\n");
        k.Syscall("ls", "/tmp");
    }

    public static void Logger(Kernel k, Process p)
    {
        for (int i = 0; i < 3; i++) k.Syscall("log", $"tick {i}");
    }

    public static void ShellProc(Kernel k, Process p)
    {
        string[] cmds =
        [
            "ls /",
            "cat /etc/hello.txt",
            "echo hi > /home/user/echo.txt",
            "ps",
            "ls /home/user"
        ];
        var output = new List<object>();
        foreach (string cmd in cmds)
        {
            var parts = cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] == "ls")
                output.Add(new object[] { "ls", k.Syscall("ls", parts.Length > 1 ? parts[1] : "/") });
            else if (parts[0] == "cat")
                output.Add(new object[] { "cat", k.Syscall("read", parts[1]) });
            else if (parts[0] == "echo" && parts.Contains(">"))
            {
                int i = Array.IndexOf(parts, ">");
                string text = string.Join(" ", parts[1..i]);
                string path = parts[i + 1];
                k.Syscall("write", path, text + "\n");
                output.Add(new object[] { "echo>", path });
            }
            else if (parts[0] == "ps")
                output.Add(new object[] { "ps", k.Syscall("ps") });
        }
        k.Syscall("write", "/tmp/shell_out.txt", Kernel.PyRepr(output));
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        var k = new Kernel();
        k.Spawn("init", DemoServices.Init, 10);
        k.Spawn("logger", DemoServices.Logger, 7);
        k.Spawn("shell", DemoServices.ShellProc, 5);
        k.Run();

        Console.WriteLine("=== TOY OS LOG ===");
        foreach (string line in k.Log) Console.WriteLine(line);

        Console.WriteLine("\n=== /proc (process table) ===");
        foreach (var p in k.Procs)
            Console.WriteLine($" pid={p.Pid} ppid={p.Ppid} name={p.Name,-8} state={p.State,-7} prio={p.Priority} exit={(p.ExitCode.HasValue ? p.ExitCode.Value.ToString() : "None")}");

        Console.WriteLine("\n=== VFS snapshot ===");
        foreach (var d in k.Vfs.Dirs.OrderBy(x => x, StringComparer.Ordinal)) Console.WriteLine(" d " + d);
        foreach (var f in k.Vfs.Files.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            string v = f.Value;
            string preview = v.Length > 40 ? v[..40] + "..." : v;
            Console.WriteLine(" f " + f.Key + " => " + Kernel.PyRepr(preview));
        }
        Console.WriteLine("\nOS simulation completed OK.");
        return 0;
    }
}
