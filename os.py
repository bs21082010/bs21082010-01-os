#!/usr/bin/env python3
"""Toy OS simulator: processes, scheduler, syscalls, VFS, pipes, simple shell."""
from collections import deque

class VFS:
    def __init__(self):
        self.files = {"/etc/hello.txt": "Hello from toy OS!\n", "/etc/motd": "Welcome to ToyOS\n"}
        self.dirs = {"/", "/etc", "/bin", "/home", "/tmp", "/proc"}
    def _norm(self, path):
        if not path.startswith('/'): path = '/' + path
        if len(path)>1 and path.endswith('/'): path=path[:-1]
        return path
    def mkdir(self, path):
        path=self._norm(path); self.dirs.add(path)
    def ls(self, path="/"):
        path=self._norm(path)
        out=[]; prefix=path.rstrip("/")+"/"
        for d in sorted(self.dirs):
            if d!=path and d.startswith(prefix) and "/" not in d[len(prefix):]: out.append(d.split("/")[-1]+"/")
        for f in sorted(self.files):
            parent="/" + "/".join(f.strip("/").split("/")[:-1]); parent="/" if parent=="" else parent
            if parent==path: out.append(f.split("/")[-1])
        return out
    def read(self, path): return self.files.get(self._norm(path))
    def write(self, path, data):
        path=self._norm(path)
        parent="/" + "/".join(path.strip("/").split("/")[:-1]); parent="/" if parent=="" else parent
        if parent not in self.dirs: raise FileNotFoundError(parent)
        self.files[path]=data; return len(data)
    def rm(self, path):
        path=self._norm(path)
        if path in self.files: del self.files[path]; return True
        return False
    def exists(self, path):
        path=self._norm(path); return path in self.files or path in self.dirs

class Pipe:
    def __init__(self): self.buf=deque(); self.closed=False
    def write(self, data): self.buf.append(data)
    def read(self):
        return self.buf.popleft() if self.buf else None

class Process:
    _next_pid = 1
    def __init__(self, name, fn, priority=0, parent=None):
        self.pid = Process._next_pid; Process._next_pid += 1
        self.ppid = parent.pid if parent else 0
        self.name=name; self.fn=fn; self.priority=priority
        self.state="READY"; self.exit_code=None
        self.fd={}  # simple fd table
        self.memory={}  # process "memory" pages (simulated)

class Kernel:
    def __init__(self):
        self.vfs=VFS(); self.procs=[]; self.ready=deque()
        self.clock=0; self.log=[]; self.current=None
        self.next_fd=3
    def spawn(self, name, fn, priority=0):
        p=Process(name, fn, priority, self.current)
        self.procs.append(p); self.ready.append(p)
        self.log.append(f"[boot] spawn pid={p.pid} ppid={p.ppid} name={name} prio={priority}")
        return p
    def syscall(self, name, *args):
        p=self.current
        if name=="write":
            path,data=args; n=self.vfs.write(path,data); self.log.append(f"[sys] pid={p.pid} write({path!r},{len(data)}B)"); return n
        if name=="read":
            path=args[0]; data=self.vfs.read(path); self.log.append(f"[sys] pid={p.pid} read({path!r})->{None if data is None else len(data)}B"); return data
        if name=="ls":
            path=args[0] if args else "/"; res=self.vfs.ls(path); self.log.append(f"[sys] pid={p.pid} ls({path!r})->{res}"); return res
        if name=="mkdir":
            self.vfs.mkdir(args[0]); self.log.append(f"[sys] pid={p.pid} mkdir({args[0]!r})"); return 0
        if name=="rm":
            ok=self.vfs.rm(args[0]); self.log.append(f"[sys] pid={p.pid} rm({args[0]!r})->{ok}"); return ok
        if name=="spawn":
            return self.spawn(args[0], args[1], args[2] if len(args)>2 else 0)
        if name=="getpid": return p.pid
        if name=="ps": return [(x.pid,x.ppid,x.name,x.state,x.priority) for x in self.procs]
        if name=="log": self.log.append(f"[proc {p.pid}] {args[0]}"); return None
        raise ValueError(name)
    def run(self, max_ticks=1000):
        ticks=0
        while self.ready and ticks<max_ticks:
            best_idx=max(range(len(self.ready)), key=lambda i: self.ready[i].priority)
            self.ready.rotate(-best_idx)
            p=self.ready.popleft(); self.current=p; p.state="RUNNING"
            self.log.append(f"[sched] run pid={p.pid} ({p.name})")
            try:
                p.fn(self,p); p.state="EXITED"; p.exit_code=0
                self.log.append(f"[exit] pid={p.pid} code=0")
            except Exception as e:
                p.state="EXITED"; p.exit_code=1
                self.log.append(f"[exit] pid={p.pid} err={e!r}")
            self.clock+=1; ticks+=1
        self.current=None

# demo processes
def init(k,p):
    k.syscall("mkdir","/home/user")
    k.syscall("write","/home/user/hello.txt", f"hello from pid {p.pid}\n")
    motd=k.syscall("read","/etc/motd")
    k.syscall("write","/home/user/motd_copy.txt", motd)
    for name in ["alpha","beta","gamma"]:
        k.syscall("write", f"/tmp/{name}.txt", f"data-{name}\n")
    k.syscall("ls","/tmp")

def logger(k,p):
    for i in range(3): k.syscall("log", f"tick {i}")

def shell_proc(k,p):
    # tiny built-in "shell" that runs commands against the VFS
    cmds = ["ls /", "cat /etc/hello.txt", "echo hi > /home/user/echo.txt", "ps", "ls /home/user"]
    out=[]
    for cmd in cmds:
        parts=cmd.split()
        if parts[0]=="ls": out.append(("ls", k.syscall("ls", parts[1] if len(parts)>1 else "/")))
        elif parts[0]=="cat": out.append(("cat", k.syscall("read", parts[1])))
        elif parts[0]=="echo" and ">" in parts:
            i=parts.index(">"); text=" ".join(parts[1:i]); path=parts[i+1]; k.syscall("write",path,text+"\n"); out.append(("echo>",path))
        elif parts[0]=="ps": out.append(("ps", k.syscall("ps")))
    k.syscall("write","/tmp/shell_out.txt", str(out))

if __name__ == "__main__":
    k=Kernel()
    k.spawn("init", init, priority=10)
    k.spawn("logger", logger, priority=7)
    k.spawn("shell", shell_proc, priority=5)
    k.run()
    print("=== TOY OS LOG ===")
    for line in k.log: print(line)
    print("\n=== /proc (process table) ===")
    for pid,ppid,name,state,prio in k.syscall.__self__ and [(p.pid,p.ppid,p.name,p.state,p.priority) for p in k.procs]:
        pass
    for p in k.procs:
        print(f" pid={p.pid} ppid={p.ppid} name={p.name:<8} state={p.state:<7} prio={p.priority} exit={p.exit_code}")
    print("\n=== VFS snapshot ===")
    for d in sorted(k.vfs.dirs): print(" d", d)
    for f in sorted(k.vfs.files):
        v=k.vfs.files[f]; preview=(v[:40]+'...') if len(v)>40 else v
        print(" f", f, "=>", repr(preview))
    print("\nOS simulation completed OK.")
