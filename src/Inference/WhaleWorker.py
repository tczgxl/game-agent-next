"""Private stdin/stdout worker for the OhWhale v0.1.0a1 installation. No listening socket."""
import hashlib
import io
import json
import os
import re
from pathlib import Path
import struct
import sys
import tempfile
import wave


def split_game_terms(text, default_lang=""):
    # The game profile is Mandarin with English key names. No online language model is needed.
    pieces = re.findall(r"[A-Za-z]+(?:[ '-][A-Za-z]+)*|[^A-Za-z]+", text)
    return [{"lang": "en" if part[0].isascii() and part[0].isalpha() else default_lang or "zh",
             "text": part} for part in pieces if part.strip()]


def offline(event, args):
    if event in {"socket.connect", "socket.getaddrinfo", "socket.sendto"}:
        raise PermissionError("Offline speech process")


def verified(root, name, digest):
    path = (root / name).resolve(strict=True)
    if not path.is_relative_to(root):
        raise ValueError("outside voice directory")
    with path.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != digest:
            raise ValueError("voice package integrity error: " + name)
    return path


def load(root, temp):
    files = verified(root, "config/downloads.json",
                     "6814221117f286adfa7b36eb7ef6e9cdb69d3ef139b1ba7456f495a9dbea8f9c")
    paths = {item["id"]: verified(root, item["destination"], item["sha256"])
             for item in json.loads(files.read_text("utf-8"))["files"]}
    defaults = verified(root, "config/config.example.json",
                        "5a741017cd7abc3210ba91090998db2d04ae0700f3e07fff61e33f278feb7632")
    ref = verified(root, "assets/voice/default.wav",
                   "982e4ca2d121183abb75a371dd8875cea317e77d0ffa7d161578c65b9e90aa1a")
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1",
                      TOKENIZERS_PARALLELISM="false", OMP_NUM_THREADS="4", MKL_NUM_THREADS="4")
    engine = root / "runtime" / "GPT-SoVITS"
    os.chdir(engine)
    sys.path.extend([str(engine), str(engine / "GPT_SoVITS")])
    import torch
    torch.set_num_threads(min(4, os.cpu_count() or 1))
    from GPT_SoVITS.TTS_infer_pack.TTS import TTS, TTS_Config
    from text.LangSegmenter import LangSegmenter
    LangSegmenter.getTexts = staticmethod(split_game_terms)
    cuda = torch.cuda.is_available()
    models = paths["s1v3.ckpt"].parent
    config = TTS_Config({"custom": {
        "version": "v2Pro", "device": "cuda" if cuda else "cpu", "is_half": cuda,
        "bert_base_path": str(models / "chinese-roberta-wwm-ext-large"),
        "cnhuhbert_base_path": str(models / "chinese-hubert-base"),
        "t2s_weights_path": str(paths["s1v3.ckpt"]),
        "vits_weights_path": str(paths["default-sovits"])}})
    config.configs_path = str(Path(temp) / "tts.yaml")
    settings = json.loads(defaults.read_text("utf-8"))["voice"]
    pipeline = TTS(config)
    pipeline.set_ref_audio(str(ref))
    return pipeline, dict(text_lang="zh", prompt_lang="zh", ref_audio_path=str(ref),
                             prompt_text=settings["prompt_text"], text_split_method="cut5",
                             use_cuda_graph=False, use_flash_attention=False, batch_size=1,
                             top_p=0.9, temperature=0.7, streaming_mode=False)


def render(model, options, text):
    if not isinstance(text, str) or not 0 < len(text) <= 180:
        raise ValueError("empty or oversized")
    text = re.sub(r"(?<![A-Za-z])esc(?![A-Za-z])", "Escape", text, flags=re.I)
    text = re.sub(r"(?<![A-Za-z])ctrl(?![A-Za-z])", "Control", text, flags=re.I)
    if re.search(r"[a-zA-Z]", text):
        import nltk
        nltk.data.path[:] = [str(Path.cwd().parent / "nltk_data")]
        for item in ("taggers/averaged_perceptron_tagger.zip", "corpora/cmudict.zip",
                     "taggers/averaged_perceptron_tagger_eng/"):
            nltk.data.find(item)
    buf = io.BytesIO()
    with wave.open(buf, "wb") as out:
        out.setnchannels(1)
        out.setsampwidth(2)
        out.setframerate(32000)
        for rate, pcm in model.run(dict(options, text=text)):
            if not pcm.size:
                continue
            if rate != 32000 or pcm.dtype.name != "int16" or pcm.ndim != 1 or buf.tell() + pcm.nbytes > 6000000:
                raise ValueError("unexpected synthesis format")
            out.writeframesraw(pcm.tobytes())
    return buf.getvalue()


def main():
    sys.addaudithook(offline)
    channel = os.fdopen(os.dup(1), "wb")
    # Libraries print progress and sometimes the text. Never write it to application logs.
    os.dup2(2, 1)
    with tempfile.TemporaryDirectory(prefix="xunji-voice-") as temp:
        model, options = load(Path.cwd().resolve(), temp)
        channel.write(b"WV01")
        channel.flush()
        for line in sys.stdin.buffer:
            try:
                wav = render(model, options, json.loads(line))
            except Exception:
                if "--diagnose" in sys.argv:
                    raise
                wav = b""
            channel.write(struct.pack("<I", len(wav)))
            channel.write(wav)
            channel.flush()


if __name__ == "__main__":
    main()
