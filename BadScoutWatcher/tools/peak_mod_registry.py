#!/usr/bin/env python3
"""
USAGE:  py peak_mod_registry.py [--out DIR] [--delay SECONDS] [--limit N] [--no-download]
SETUP:  py -m pip install dnfile        (install for the whole interpreter, NOT --user: the
                                          analysis workers run with -I, which ignores user site-packages)

Builds a registry of PEAK mods' network signals (RPC names, Photon player-property keys) and of
their BepInEx plugin ids (so the host's PEAKLib.Core plugin list can show names, not ids).

What it does:
  1. Downloads the package list from the public Thunderstore API (read-only, no login).
  2. Downloads each mod's latest zip into OUT/mods/<Owner-Name>/ (skips existing, polite delay).
  3. Reads each DLL as DATA ONLY via .NET metadata parsing (dnfile). Nothing from a mod is ever
     loaded, imported or executed. Each DLL is parsed in a separate `python -I` subprocess with an
     empty working folder, a minimal environment, a timeout, and the path passed as an argument.
  4. Writes OUT/registry.txt   ("rpc: <Name> = <Mod>" / "prop: <key> = <Mod>", or "= ambiguous",
                               and "guid: <plugin id> = <Mod name>" from each [BepInPlugin] attribute)
  5. Writes OUT/report.txt     (no-network mods, unreadable zips/DLLs, ambiguous names, totals)

It never touches the game or BepInEx folders, installs nothing, and sends nothing but plain
GET requests to thunderstore.io (a generic User-Agent, no personal or machine data).
"""
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
import zipfile
from pathlib import PurePosixPath

API_URL = "https://thunderstore.io/c/peak/api/v1/package/"
USER_AGENT = "peak-mod-registry/1.0 (read-only local analysis script)"

MAX_ZIP_BYTES = 300 * 1024 * 1024
MAX_DLL_BYTES = 100 * 1024 * 1024
MAX_ZIP_ENTRIES = 5000
WORKER_TIMEOUT = 90
MAX_IL_BYTES = 2 * 1024 * 1024

# Libraries commonly bundled in mod zips; they are not the mod's own network code.
SKIP_DLL_PREFIXES = (
    "photon", "0harmony", "harmony", "mono.", "system.", "microsoft.", "unityengine",
    "unity.", "bepinex", "netstandard", "mscorlib", "newtonsoft", "assembly-csharp",
    "tmpro", "textmeshpro", "fishnet", "mirror", "steamworks", "facepunch", "sirenix",
    "monomod", "mmhook", "interop", "il2cpp",
)

# ----------------------------------------------------------------------------
# WORKER MODE: parse ONE dll as data and print JSON. Runs under `python -I`.
# ----------------------------------------------------------------------------

ONE = {0x0E, 0x0F, 0x10, 0x11, 0x12, 0x13, 0x1F, 0xDE} | set(range(0x2B, 0x38))
FOUR = ({0x20, 0x22, 0x27, 0x28, 0x29, 0x6F, 0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x79,
         0x7B, 0x7C, 0x7D, 0x7E, 0x7F, 0x80, 0x81, 0x8C, 0x8D, 0x8F, 0xA3, 0xA4, 0xA5,
         0xC2, 0xC6, 0xD0, 0xDD} | set(range(0x38, 0x45)))
EIGHT = {0x21, 0x23}
FE_SIZES = {0x06: 4, 0x07: 4, 0x09: 2, 0x0A: 2, 0x0B: 2, 0x0C: 2, 0x0D: 2, 0x0E: 2,
            0x12: 1, 0x15: 4, 0x16: 4, 0x19: 1, 0x1C: 4}


def _s(x):
    v = getattr(x, "value", x)
    if v is None:
        return ""
    if isinstance(v, bytes):
        return v.decode("utf-8", "ignore")
    return str(v)


def _walk_il(code):
    """Yield (opcode, operand_bytes). Pure byte decoding, no execution."""
    i, n = 0, len(code)
    while i < n:
        op = code[i]
        i += 1
        if op == 0xFE:
            if i >= n:
                return
            op2 = code[i]
            i += 1
            size = FE_SIZES.get(op2, 0)
            yield 0xFE00 | op2, code[i:i + size]
            i += size
        elif op == 0x45:  # switch
            if i + 4 > n:
                return
            cnt = int.from_bytes(code[i:i + 4], "little")
            yield op, b""
            i += 4 + 4 * min(cnt, 1_000_000)
        else:
            size = 1 if op in ONE else 4 if op in FOUR else 8 if op in EIGHT else 0
            yield op, code[i:i + size]
            i += size


def _method_code(pe, rva):
    if not rva:
        return b""
    head = pe.get_data(rva, 12)
    if not head:
        return b""
    b = head[0]
    if (b & 3) == 2:  # tiny header
        return pe.get_data(rva + 1, b >> 2)
    if (b & 3) == 3:  # fat header
        hdr = int.from_bytes(head[0:2], "little")
        hdr_size = (hdr >> 12) * 4
        code_size = int.from_bytes(head[4:8], "little")
        if code_size > MAX_IL_BYTES:
            return b""
        return pe.get_data(rva + hdr_size, code_size)
    return b""


def _user_string(pe, off):
    heap = pe.net.user_strings
    for fn in ("get_us", "get"):
        f = getattr(heap, fn, None)
        if not f:
            continue
        try:
            r = f(off)
            if r is None:
                continue
            v = getattr(r, "value", r)
            if isinstance(v, bytes):
                v = v.decode("utf-16-le", "ignore")
            return v
        except Exception:
            continue
    return None


def _good_key(s):
    return bool(s) and len(s) <= 64 and s.isprintable() and not s.isspace()


def _read_ser_string(blob, pos):
    """One SerString of a custom-attribute blob: packed length + UTF-8 bytes (0xFF = null). Returns (text, new_pos)."""
    if pos >= len(blob):
        raise ValueError("blob ended")
    b = blob[pos]
    if b == 0xFF:
        return None, pos + 1
    if b & 0x80 == 0:
        n, pos = b, pos + 1
    elif b & 0xC0 == 0x80:
        n, pos = ((b & 0x3F) << 8) | blob[pos + 1], pos + 2
    else:
        n, pos = ((b & 0x1F) << 24) | (blob[pos + 1] << 16) | (blob[pos + 2] << 8) | blob[pos + 3], pos + 4
    if n > 512 or pos + n > len(blob):
        raise ValueError("bad string length")
    return blob[pos:pos + n].decode("utf-8", "ignore"), pos + n


def _bepinplugin(blob):
    """[BepInPlugin(guid, name, version)] -> (guid, name, version), or None. Pure byte decoding."""
    if len(blob) < 5 or blob[0] != 0x01 or blob[1] != 0x00:
        return None
    pos = 2
    out = []
    for _ in range(3):
        s, pos = _read_ser_string(blob, pos)
        out.append(s or "")
    return tuple(out)


_GUID_RE = re.compile(rb"\x01\x00[\x03-\x7f][A-Za-z0-9_.\-]{3,}")
_GUID_OK = re.compile(r"^[A-Za-z0-9_.\-]{3,127}$")
_VER_OK = re.compile(r"^\d+(\.\d+){0,3}([-+][0-9A-Za-z.\-+]+)?$")


def _ser_plain(b, pos):
    if pos >= len(b) or b[pos] == 0xFF or b[pos] & 0x80:
        return None, pos
    n = b[pos]
    s = b[pos + 1:pos + 1 + n]
    return (s, pos + 1 + n) if len(s) == n else (None, pos)


def _scan_plugin_bytes(data):
    """Fallback when the metadata reader finds no [BepInPlugin]: look for its attribute blob in the raw bytes
    (01 00, three strings guid / name / version, 00 00). Pure byte matching, nothing is loaded."""
    found = set()
    for m in _GUID_RE.finditer(data):
        g, pos = _ser_plain(data, m.start() + 2)
        if g is None:
            continue
        n, pos = _ser_plain(data, pos)
        v, pos = _ser_plain(data, pos) if n is not None else (None, pos)
        if n is None or v is None or data[pos:pos + 2] != b"\x00\x00":
            continue
        try:
            gs, ns, vs = g.decode("ascii"), n.decode("utf-8"), v.decode("ascii")
        except UnicodeDecodeError:
            continue
        if _GUID_OK.match(gs) and _VER_OK.match(vs) and ns.strip() and ns.isprintable():
            found.add((gs, ns, vs))
    return found


_TABLE_SET = ("set_Item", "Add")
_TABLE_GET = ("get_Item", "ContainsKey", "TryGetValue", "Remove")
_TABLE_SET = list(_TABLE_SET)
_TABLE_GET = list(_TABLE_GET)
# IL that ends a statement-like run: calls, returns, throws, branches (used to find the constants pushed for one call)
_IL_BREAKS = {0x28, 0x29, 0x6F, 0x73, 0x2A, 0x7A, 0xDD, 0xDE} | set(range(0x2B, 0x46))


def pick_key_piece(pieces, call_index, is_set, window=8):
    """pieces: [(il index, "str" | "arg", text | parameter position)] in order. Returns the piece that is the key of the table call at
    call_index, or None. For a set (set_Item / Add) with two pieces right before the call the earlier is the key (the later is the value);
    for a read the last piece is the key."""
    near = [p for p in pieces if call_index - window <= p[0] < call_index]
    if not near:
        return None
    if is_set and len(near) >= 2 and near[-1][0] == call_index - 1:
        return near[-2]
    return near[-1]


def worker(path):
    import dnfile  # parser only; never loads the assembly

    result = {"managed": True, "rpcs": [], "props": [], "plugins": []}
    try:
        pe = dnfile.dnPE(path)
    except Exception as e:
        result.update(managed=False, error="parse failed: %s" % e)
        print(json.dumps(result))
        return
    if pe.net is None or pe.net.mdtables is None:
        result["managed"] = False
        print(json.dumps(result))
        return

    md = pe.net.mdtables
    methods = list(md.MethodDef.rows) if md.MethodDef else []
    memberrefs = list(md.MemberRef.rows) if md.MemberRef else []
    rpcs, props = set(), set()

    # 1) methods tagged [PunRPC] or named like RPCs
    punrpc_rows = set()
    plugins = set()
    if md.CustomAttribute:
        for ca in md.CustomAttribute.rows:
            try:
                parent = ca.Parent.row
                ctor = ca.Type.row
                cls = getattr(ctor, "Class", None)
                cls = cls.row if cls is not None else None
                type_name = _s(getattr(cls, "TypeName", None))
                if type_name == "PunRPCAttribute":
                    punrpc_rows.add(id(parent))
                elif type_name in ("BepInPlugin", "BepInPluginAttribute"):
                    value = getattr(ca, "Value", None)
                    blob = getattr(value, "value", value)
                    if isinstance(blob, (bytes, bytearray)):
                        info = _bepinplugin(bytes(blob))
                        if info and _good_key(info[0]):
                            plugins.add(info)
            except Exception:
                continue
    for m in methods:
        name = _s(m.Name)
        if not name:
            continue
        low = name.lower()
        if id(m) in punrpc_rows or ((name.endswith("RPC") or name.startswith("RPC")) and low != "rpc"):
            rpcs.add(name)

    # 2) IL scan for string constants used with RPC calls and Photon Hashtable keys
    def is_object_dictionary(cls):
        """A TypeSpec such as Dictionary<object, object> (what a call on a Photon Hashtable is often compiled to): generic instance of two objects."""
        try:
            sig = getattr(cls, "Signature", None)
            blob = getattr(sig, "value", sig)
            return isinstance(blob, (bytes, bytearray)) and len(blob) >= 6 and blob[0] == 0x15 and bytes(blob[-3:]) == b"\x02\x1c\x1c"
        except Exception:
            return False

    def resolve(token):
        """-> (name, namespace, type name, is Dictionary<object, object>, MethodDef rid or 0), or None."""
        table, rid = token >> 24, token & 0xFFFFFF
        try:
            if table == 0x0A and 0 < rid <= len(memberrefs):
                r = memberrefs[rid - 1]
                cls = r.Class.row
                return (_s(r.Name), _s(getattr(cls, "TypeNamespace", None)),
                        _s(getattr(cls, "TypeName", None)), is_object_dictionary(cls), 0)
            if table == 0x06 and 0 < rid <= len(methods):
                return _s(methods[rid - 1].Name), "", "", False, rid
        except Exception:
            pass
        return None

    def is_photon_table(ns, tn, obj_dict):
        return obj_dict or (tn == "Hashtable" and ns.startswith("ExitGames"))

    # Two things a plain "last string before the call" gets wrong (see pick_key_piece):
    #   1. new Hashtable { [key] = "1.0.1" }: the last string is the value, the earlier one is the key.
    #   2. A helper Advertise(string propertyKey, ...) that sets the key it is given: the helper is found by the Hashtable call that uses its
    #      parameter, and the constant passed at every call of the helper is then a key (how mods merged into one DLL set their keys).
    forwarders = {}   # MethodDef rid -> position of the parameter used as the key
    method_codes = []

    for mi, m in enumerate(methods):
        try:
            code = _method_code(pe, m.Rva)
        except Exception:
            continue
        if not code:
            continue
        method_codes.append((mi + 1, m, code))
        is_static = bool(getattr(getattr(m, "Flags", None), "mdStatic", False))
        pieces = []           # (index, "str", text) or (index, "arg", parameter position)
        last_str, last_k = None, -999
        for k, (op, operand) in enumerate(_walk_il(code)):
            if op == 0x72 and len(operand) == 4:
                tok = int.from_bytes(operand, "little")
                if (tok >> 24) == 0x70:
                    last_str, last_k = _user_string(pe, tok & 0xFFFFFF), k
                    pieces.append((k, "str", last_str))
            elif op in (0x02, 0x03, 0x04, 0x05, 0x0E) or op == 0xFE09:
                arg = op - 0x02 if op <= 0x05 else (operand[0] if op == 0x0E and len(operand) == 1 else int.from_bytes(operand[:2], "little"))
                pos = arg - (0 if is_static else 1)
                if pos >= 0:
                    pieces.append((k, "arg", pos))
            elif op in (0x28, 0x6F, 0x73) and len(operand) == 4:
                r = resolve(int.from_bytes(operand, "little"))
                if not r:
                    continue
                name, ns, tn, obj_dict, _rid = r
                if name in ("RPC", "RpcSecure") and "PhotonView" in tn:
                    if _good_key(last_str) and k - last_k <= 12:
                        rpcs.add(last_str)
                elif is_photon_table(ns, tn, obj_dict) and name in _TABLE_SET + _TABLE_GET:
                    picked = pick_key_piece(pieces, k, name in _TABLE_SET)
                    if picked is None:
                        continue
                    if picked[1] == "str":
                        if _good_key(picked[2]):
                            props.add(picked[2])
                    elif mi + 1 not in forwarders:
                        forwarders[mi + 1] = picked[2]

    if forwarders:
        for _rid, m, code in method_codes:
            instrs = list(_walk_il(code))
            for k, (op, operand) in enumerate(instrs):
                if op not in (0x28, 0x6F, 0x73) or len(operand) != 4:
                    continue
                tok = int.from_bytes(operand, "little")
                if (tok >> 24) != 0x06 or (tok & 0xFFFFFF) not in forwarders:
                    continue
                position = forwarders[tok & 0xFFFFFF]
                strings = []
                for j in range(k - 1, max(-1, k - 13), -1):
                    if instrs[j][0] in _IL_BREAKS:
                        break
                    if instrs[j][0] == 0x72 and len(instrs[j][1]) == 4:
                        st = int.from_bytes(instrs[j][1], "little")
                        if (st >> 24) == 0x70:
                            strings.insert(0, _user_string(pe, st & 0xFFFFFF))
                if position < len(strings) and _good_key(strings[position]):
                    props.add(strings[position])

    result["rpcs"] = sorted(rpcs)
    result["props"] = sorted(props)
    if not plugins:
        try:
            with open(path, "rb") as fh:
                plugins = _scan_plugin_bytes(fh.read(MAX_DLL_BYTES))
        except Exception:
            pass
    result["plugins"] = sorted(plugins)
    print(json.dumps(result))


# ----------------------------------------------------------------------------
# ORCHESTRATOR
# ----------------------------------------------------------------------------

def clean_name(s):
    """A display name for one registry line: no control characters, no line breaks, at most 60 characters."""
    return " ".join("".join(c if c.isprintable() else " " for c in s).split())[:60]


def safe_name(s):
    return re.sub(r"[^A-Za-z0-9._-]", "_", s)[:100] or "_"


def http_get(url, dest=None, max_bytes=None, retries=4):
    delay = 3
    for attempt in range(retries):
        req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Accept-Encoding": "gzip"})
        try:
            with urllib.request.urlopen(req, timeout=120) as resp:
                gz = resp.headers.get("Content-Encoding") == "gzip"
                if dest is None:
                    data = resp.read()
                    if gz:
                        import gzip
                        data = gzip.decompress(data)
                    return data
                part = dest + ".part"
                total = 0
                with open(part, "wb") as f:
                    while True:
                        chunk = resp.read(1 << 16)
                        if not chunk:
                            break
                        total += len(chunk)
                        if max_bytes and total > max_bytes:
                            raise ValueError("download exceeds size limit")
                        f.write(chunk)
                os.replace(part, dest)
                return None
        except urllib.error.HTTPError as e:
            if e.code in (429, 500, 502, 503, 504) and attempt < retries - 1:
                wait = int(e.headers.get("Retry-After", delay)) if e.code == 429 else delay
                time.sleep(min(wait, 120))
                delay *= 2
                continue
            raise
        except (urllib.error.URLError, TimeoutError):
            if attempt < retries - 1:
                time.sleep(delay)
                delay *= 2
                continue
            raise
    raise RuntimeError("unreachable")


def extract_dlls(zip_path, dest):
    """Write only *.dll entries (flattened, sanitised names) into dest. Returns (paths, notes)."""
    if os.path.isdir(dest):
        shutil.rmtree(dest)
    os.makedirs(dest)
    paths, notes = [], []
    with zipfile.ZipFile(zip_path) as zf:
        infos = zf.infolist()
        if len(infos) > MAX_ZIP_ENTRIES:
            raise ValueError("too many entries in zip")
        used = set()
        for info in infos:
            if info.is_dir() or not info.filename.lower().endswith(".dll"):
                continue
            base = PurePosixPath(info.filename.replace("\\", "/")).name
            if base.lower().startswith(SKIP_DLL_PREFIXES):
                continue
            out_name = safe_name(base)
            i = 1
            while out_name.lower() in used:
                out_name = "%d_%s" % (i, safe_name(base))
                i += 1
            used.add(out_name.lower())
            with zf.open(info) as src:
                data = src.read(MAX_DLL_BYTES + 1)
            if len(data) > MAX_DLL_BYTES:
                notes.append("%s: too large, skipped" % base)
                continue
            p = os.path.join(dest, out_name)
            with open(p, "wb") as f:
                f.write(data)
            paths.append(p)
    return paths, notes


def run_worker(dll, workdir):
    cmd = [sys.executable, "-I", os.path.abspath(__file__), "--worker", os.path.abspath(dll)]
    env = {k: v for k, v in os.environ.items() if k.upper() in ("SYSTEMROOT", "TEMP", "TMP")}
    try:
        p = subprocess.run(cmd, cwd=workdir, env=env, capture_output=True,
                           timeout=WORKER_TIMEOUT, stdin=subprocess.DEVNULL)
    except subprocess.TimeoutExpired:
        return None, "timeout"
    if p.returncode != 0:
        return None, "worker error: " + p.stderr.decode("utf-8", "ignore")[-200:].strip()
    try:
        return json.loads(p.stdout[:5_000_000].decode("utf-8", "ignore")), None
    except Exception as e:
        return None, "bad worker output: %s" % e


def preflight():
    p = subprocess.run([sys.executable, "-I", "-c", "import dnfile"], capture_output=True,
                       stdin=subprocess.DEVNULL)
    if p.returncode != 0:
        sys.exit("The 'dnfile' package is not available to `python -I`.\n"
                 "Install it for the whole interpreter:  %s -m pip install dnfile\n"
                 "(not with --user, which -I ignores)" % sys.executable)


def parse_args(argv):
    opts = {"out": "peak_registry", "delay": 1.5, "limit": 0, "download": True}
    it = iter(argv)
    for a in it:
        if a == "--out":
            opts["out"] = next(it)
        elif a == "--delay":
            opts["delay"] = float(next(it))
        elif a == "--limit":
            opts["limit"] = int(next(it))
        elif a == "--no-download":
            opts["download"] = False
        else:
            sys.exit(__doc__)
    return opts


def main():
    opts = parse_args(sys.argv[1:])
    out = os.path.abspath(opts["out"])
    mods_dir = os.path.join(out, "mods")
    os.makedirs(mods_dir, exist_ok=True)
    preflight()

    # 1) package list
    list_path = os.path.join(out, "package_list.json")
    print("Downloading package list ...")
    try:
        raw = http_get(API_URL)
        with open(list_path, "wb") as f:
            f.write(raw)
        packages = json.loads(raw)
    except Exception as e:
        if os.path.exists(list_path):
            print("  failed (%s); using cached package_list.json" % e)
            with open(list_path, "rb") as f:
                packages = json.load(f)
        else:
            sys.exit("Could not get the package list: %s" % e)

    entries = []
    for pkg in packages:
        try:
            v = pkg["versions"][0]
            entries.append({"name": pkg["name"], "owner": pkg["owner"],
                            "full_name": pkg.get("full_name") or "%s-%s" % (pkg["owner"], pkg["name"]),
                            "version": v["version_number"], "url": v["download_url"]})
        except (KeyError, IndexError, TypeError):
            continue
    if opts["limit"]:
        entries = entries[:opts["limit"]]
    print("%d packages" % len(entries))

    cache_path = os.path.join(out, "findings.json")
    cache = {}
    if os.path.exists(cache_path):
        try:
            with open(cache_path, "r", encoding="utf-8") as f:
                cache = json.load(f)
        except Exception:
            cache = {}

    workdir = tempfile.mkdtemp(prefix="empty_work_", dir=out)  # stays empty
    bad_zips, bad_dlls, download_fail, notes = [], [], [], []
    findings = {}  # full_name -> {"name", "rpcs", "props", "dlls"}

    try:
        for i, e in enumerate(entries, 1):
            tag = "[%d/%d] %s %s" % (i, len(entries), e["full_name"], e["version"])
            mdir = os.path.join(mods_dir, safe_name(e["full_name"]))
            zpath = os.path.join(mdir, "%s-%s.zip" % (safe_name(e["full_name"]), safe_name(e["version"])))
            key = "%s@%s" % (e["full_name"], e["version"])

            if not os.path.exists(zpath):
                if not opts["download"]:
                    continue
                os.makedirs(mdir, exist_ok=True)
                print(tag, "- downloading")
                try:
                    http_get(e["url"], dest=zpath, max_bytes=MAX_ZIP_BYTES)
                except Exception as ex:
                    download_fail.append("%s: %s" % (e["full_name"], ex))
                    print("   download failed:", ex)
                    continue
                time.sleep(opts["delay"])
            else:
                print(tag, "- have zip")

            # records from an older run have no "plugins" entry: analyse those again so they get their plugin ids
            if key in cache and "plugins" in cache[key]:
                findings[e["full_name"]] = cache[key]
                continue

            if not zipfile.is_zipfile(zpath):
                bad_zips.append("%s (not a valid zip)" % e["full_name"])
                continue
            try:
                dlls, ex_notes = extract_dlls(zpath, os.path.join(mdir, "dlls"))
            except Exception as ex:
                bad_zips.append("%s (%s)" % (e["full_name"], ex))
                continue
            notes += ["%s: %s" % (e["full_name"], n) for n in ex_notes]

            rec = {"name": e["name"], "rpcs": [], "props": [], "plugins": [], "dlls": 0}
            rp, pr, pl = set(), set(), set()
            for d in dlls:
                res, err = run_worker(d, workdir)
                dn = "%s/%s" % (e["full_name"], os.path.basename(d))
                if err:
                    bad_dlls.append("%s (%s)" % (dn, err))
                    continue
                if not res.get("managed"):
                    if res.get("error"):
                        bad_dlls.append("%s (%s)" % (dn, res["error"]))
                    continue
                rec["dlls"] += 1
                rp.update(res["rpcs"])
                pr.update(res["props"])
                pl.update(tuple(x) for x in res.get("plugins", []))
            rec["rpcs"], rec["props"] = sorted(rp), sorted(pr)
            rec["plugins"] = sorted(pl)
            findings[e["full_name"]] = rec
            cache[key] = rec
            with open(cache_path, "w", encoding="utf-8") as f:
                json.dump(cache, f)
    finally:
        shutil.rmtree(workdir, ignore_errors=True)

    # 4) registry
    rpc_map, prop_map = {}, {}
    for full, rec in findings.items():
        for r in rec["rpcs"]:
            rpc_map.setdefault(r, {})[full] = rec["name"]
        for p in rec["props"]:
            prop_map.setdefault(p, {})[full] = rec["name"]

    # plugin id -> {package: display name}. The BepInPlugin name is what a player knows the mod by; fall back to the package name.
    guid_map = {}
    for full, rec in findings.items():
        for plugin in rec.get("plugins", []):
            guid, pname = plugin[0].strip(), (plugin[1] if len(plugin) > 1 else "").strip()
            if guid:
                guid_map.setdefault(guid, {})[full] = clean_name(pname) or rec["name"]

    lines, ambiguous = [], []
    for kind, mp in (("rpc", rpc_map), ("prop", prop_map)):
        for key in sorted(mp, key=str.lower):
            owners = mp[key]
            if len(owners) > 1:
                lines.append("%s: %s = ambiguous" % (kind, key))
                ambiguous.append("%s: %s -> %s" % (kind, key, ", ".join(sorted(owners))))
            else:
                lines.append("%s: %s = %s" % (kind, key, next(iter(owners.values()))))
    shared_guids = []
    for guid in sorted(guid_map, key=str.lower):
        owners = guid_map[guid]
        first = sorted(owners)[0]
        lines.append("guid: %s = %s" % (guid, owners[first]))
        if len(owners) > 1:
            shared_guids.append("%s -> %s" % (guid, ", ".join(sorted(owners))))
    with open(os.path.join(out, "registry.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + ("\n" if lines else ""))

    # 5) report
    no_net = sorted(r["name"] for r in findings.values() if not r["rpcs"] and not r["props"])
    no_dll = sorted(r["name"] for r in findings.values() if r["dlls"] == 0)
    rep = []
    rep.append("PEAK mod registry report")
    rep.append("========================")
    rep.append("Mods analysed:            %d" % len(findings))
    rep.append("Mods with findings:       %d" % (len(findings) - len(no_net)))
    rep.append("Mods without network cmds: %d" % len(no_net))
    rep.append("RPC names:                %d" % len(rpc_map))
    rep.append("Property keys:            %d" % len(prop_map))
    rep.append("Plugin ids:               %d" % len(guid_map))
    rep.append("Registry lines:           %d (ambiguous: %d)" % (len(lines), len(ambiguous)))
    rep.append("Unreadable zips:          %d" % len(bad_zips))
    rep.append("Unreadable DLLs:          %d" % len(bad_dlls))
    rep.append("Download failures:        %d" % len(download_fail))
    rep.append("")
    rep.append("Mods with no network commands (recognised by name only):")
    rep += ["  " + n for n in no_net] or ["  (none)"]
    rep.append("")
    rep.append("Mods with no readable .NET DLL (subset of the above):")
    rep += ["  " + n for n in no_dll] or ["  (none)"]
    rep.append("")
    rep.append("Ambiguous names (used by several mods):")
    rep += ["  " + a for a in ambiguous] or ["  (none)"]
    rep.append("")
    rep.append("Plugin ids found in several packages (the first package's name was used):")
    rep += ["  " + a for a in shared_guids] or ["  (none)"]
    no_id = sorted(r["name"] for r in findings.values() if r["dlls"] > 0 and not r.get("plugins"))
    rep.append("")
    rep.append("Mods with a readable DLL but no [BepInPlugin] id:")
    rep += ["  " + n for n in no_id] or ["  (none)"]
    rep.append("")
    rep.append("Zips that could not be read:")
    rep += ["  " + b for b in bad_zips] or ["  (none)"]
    rep.append("")
    rep.append("DLLs that could not be read:")
    rep += ["  " + b for b in bad_dlls] or ["  (none)"]
    rep.append("")
    rep.append("Download failures:")
    rep += ["  " + b for b in download_fail] or ["  (none)"]
    if notes:
        rep.append("")
        rep.append("Other notes:")
        rep += ["  " + n for n in notes]
    with open(os.path.join(out, "report.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(rep) + "\n")

    print("\nDone. %d registry lines -> %s" % (len(lines), os.path.join(out, "registry.txt")))
    print("Report -> %s" % os.path.join(out, "report.txt"))


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--worker":
        worker(sys.argv[2])
    else:
        main()
