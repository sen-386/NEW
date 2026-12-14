"""Veyra English-to-Arabic translation sidecar using CTranslate2 int8 on CPU.
Greedy decoding uses one worker, bounded input/output lengths, and the OPUS-MT
Arabic target token. The model directory may be bundled or installed in the
user's local app data; inference remains local.
Protocol: one JSON object per stdin line {"id", "text"} -> one per stdout line
{"id", "ar", "ms"}; {"ready": ...} is printed after the model is loaded.
Usage: python -I -u quick.py <model dir>        SPDX-License-Identifier: AGPL-3.0-only"""
import json
import os
import sys
import time


def blocked() -> None:
    """An import failed: was it Windows refusing one of our modules (Smart App Control, owner's report 2026-11-22)? Python's
    message carries no code, so each native file is loaded once by hand to read the Win32 error (4550–4559). Prints
    {"blocked": <file>, "winerror": n} for the app; nothing when no file is blocked."""
    try:
        import ctypes
        import glob
        # The bundled Python is the embeddable one (os.__file__ sits in python313.zip): its packages are in <prefix>\Lib\site-packages.
        bases = [os.path.join(sys.prefix, "Lib", "site-packages")] + [p for p in sys.path if p.endswith("site-packages")]
        base = next((b for b in bases if os.path.isdir(b)), bases[0])
        for pkg in ("ctranslate2", "sentencepiece", "numpy", "numpy.libs"):
            for f in sorted(glob.glob(os.path.join(base, pkg, "**", "*.[dp][ly][ld]"), recursive=True)):
                try:
                    ctypes.WinDLL(f)
                except OSError as e:
                    if 4550 <= (getattr(e, "winerror", 0) or 0) <= 4559:
                        print(json.dumps({"blocked": os.path.basename(f), "winerror": e.winerror}), flush=True)
                        return
    except Exception:
        pass


def model_place(model: str):
    """Where the model is read from: ("path", the folder) when its path is plain ASCII, ("short", its 8.3 name) when Windows has
    one that is ASCII, else ("memory", None): every file read into memory by Python (which opens any path). SARD_QUICK_FORCE_MEMORY=1
    (the build's check only) takes the memory way."""
    if os.environ.get("SARD_QUICK_FORCE_MEMORY") == "1":
        return "memory", None
    try:
        model.encode("ascii")
        return "path", model
    except UnicodeEncodeError:
        pass
    try:
        import ctypes
        buf = ctypes.create_unicode_buffer(32768)
        n = ctypes.windll.kernel32.GetShortPathNameW(model, buf, 32768)
        if 0 < n < 32768:
            buf.value.encode("ascii")
            return "short", buf.value
    except Exception:
        pass
    return "memory", None


def main() -> None:
    sys.stdin.reconfigure(encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8")
    model = sys.argv[1]
    t0 = time.perf_counter()
    try:
        import ctranslate2
        import sentencepiece as spm
    except ImportError:
        blocked()
        raise

    threads = max(1, min(4, (os.cpu_count() or 2) // 2))
    # A Windows user folder with Arabic letters (C:\\Users\\مساعد\\…, customer u_977298e2, 0.2.23-0.3.3): sentencepiece and CTranslate2
    # open their files by a narrow path and found nothing («NOT_FOUND … source.spm»), so the quick translator never started. An
    # ASCII path loads as before; else the folder's short 8.3 name; else every model file from memory (no path at all).
    how, where = model_place(model)
    if where is not None:
        src = spm.SentencePieceProcessor(model_file=os.path.join(where, "source.spm"))
        tgt = spm.SentencePieceProcessor(model_file=os.path.join(where, "target.spm"))
        tr = ctranslate2.Translator(where, device="cpu", compute_type="int8", intra_threads=threads, inter_threads=1)
    else:
        files = {}
        for name in os.listdir(model):
            p = os.path.join(model, name)
            if os.path.isfile(p):
                with open(p, "rb") as f:
                    files[name] = f.read()
        src = spm.SentencePieceProcessor(model_proto=files["source.spm"])
        tgt = spm.SentencePieceProcessor(model_proto=files["target.spm"])
        tr = ctranslate2.Translator("sard-quick-model", device="cpu", compute_type="int8", intra_threads=threads, inter_threads=1,
                                    files=files)
        files.clear()

    def translate(text: str, beams: int = 1) -> str:
        pieces = src.encode(text.strip()[:500], out_type=str)
        # beams=1 keeps the streamer's greedy path; a larger beam asks the model to
        # weigh several readings and usually returns a more natural Arabic sentence.
        r = tr.translate_batch([[">>ara<<"] + pieces + ["</s>"]], beam_size=max(1, min(5, beams)),
                               length_penalty=1.0, max_decoding_length=min(256, 2 * len(pieces) + 16))
        return tgt.decode(r[0].hypotheses[0]).strip()

    translate("Ready.", 1)
    print(json.dumps({"ready": True, "load_ms": round((time.perf_counter() - t0) * 1000), "threads": threads,
                      "ctranslate2": ctranslate2.__version__, "model": how}), flush=True)
    broken = False
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
        except ValueError:
            continue
        t = time.perf_counter()
        ar = ""
        if not broken:
            try:
                beams = int(req.get("beams") or 1)
                ar = translate(str(req.get("text", "")), beams)
            except Exception as e:  # the Streamer's rule: broken for the rest of the run; the server's answer still comes
                broken = True
                print("translate failed: " + repr(e), file=sys.stderr, flush=True)
        print(json.dumps({"id": req.get("id"), "ar": ar or None, "ms": round((time.perf_counter() - t) * 1000)}, ensure_ascii=False), flush=True)


if __name__ == "__main__":
    main()
