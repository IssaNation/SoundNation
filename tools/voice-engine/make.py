"""Makes the lists of what SoundNation downloads for the voice changer: the parts of its engine, and free voices.

    python tools/voice-engine/make.py lists <cache>            writes engine.json and voices.json
    python tools/voice-engine/make.py check                    asks whether everything on the lists can still be had
    python tools/voice-engine/make.py engine <cache> <folder>  puts an engine together as SoundNation does, to try it

The cache is a folder that keeps the downloads, about 4 GB. Needs Python 3.12 or later and nothing else. See README.md.
"""

import hashlib
import json
import pathlib
import re
import shutil
import sys
import urllib.parse
import urllib.request
import zipfile

LISTS = pathlib.Path(__file__).parents[2] / "src/SoundNation.Core/VoiceChanging/Fetching"
SITE = "runtime/Lib/site-packages"

PYTHON = "3.12.10"
TORCH = "2.7.1"
CUDA = "cu128"  # its PyTorch has code for the GTX 10 series and everything after it, up to the RTX 50 series
RVC = "8f2fdbf483955f924b4c87ab34919170d0b704ed"  # the tag 2.3.260718
WEIGHTS = "e6d0c1a17da07c33557852f9dfa2bd44cc75737d"
VOICES = "005c2f948ee9dafd7e3aa7f261b4c3a24beebeef"

# Those of RVC's own package for Windows, as far as the helper needs them. PyPI does not always say the license in a way that can be used.
PACKAGES = """
numpy 1.26.4 BSD-3-Clause
faiss-cpu 1.14.3 MIT
scipy 1.17.1 BSD-3-Clause
transformers 4.49.0 Apache-2.0
tokenizers 0.21.4 Apache-2.0
safetensors 0.8.0 Apache-2.0
huggingface-hub 0.36.2 Apache-2.0
librosa 0.10.2.post1 ISC
certifi 2026.6.17 MPL-2.0
charset-normalizer 3.4.9 MIT
colorama 0.4.6 BSD-3-Clause
decorator 5.3.1 BSD-2-Clause
filelock 3.30.3 MIT
idna 3.18 BSD-3-Clause
jinja2 3.1.6 BSD-3-Clause
joblib 1.5.3 BSD-3-Clause
lazy-loader 0.5 BSD-3-Clause
markupsafe 3.0.3 BSD-3-Clause
mpmath 1.3.0 BSD-3-Clause
msgpack 1.2.1 Apache-2.0
networkx 3.6.1 BSD-3-Clause
packaging 26.2 Apache-2.0 OR BSD-2-Clause
pyyaml 6.0.3 MIT
regex 2026.7.10 Apache-2.0 AND CNRI-Python
requests 2.34.2 Apache-2.0
sympy 1.14.0 BSD-3-Clause
tqdm 4.69.0 MPL-2.0 AND MIT
typing-extensions 4.16.0 PSF-2.0
urllib3 2.7.0 MIT
""".strip().splitlines()

RVC_FILES = """
infer/rtrvc.py infer/hubert.py infer/rmvpe.py
infer/module/attentions.py infer/module/commons.py infer/module/models.py infer/module/modules.py infer/module/transforms.py
tools/cuda_graph.py tools/file_io.py i18n/i18n.py i18n/locale/en_US.json
configs/config.py configs/v1/32k.json configs/v1/40k.json configs/v1/48k.json configs/v2/32k.json configs/v2/48k.json LICENSE
""".split()

WEIGHT_FILES = {
    "hubert_base/config.json": "assets/hubert_base/config.json",
    "hubert_base/preprocessor_config.json": "assets/hubert_base/preprocessor_config.json",
    "hubert_base/pytorch_model.bin": "assets/hubert_base/pytorch_model.bin",
    "rmvpe.pt": "assets/rmvpe/rmvpe.pt",
    "使用需遵守的协议-LICENSE.txt": "assets/LICENSE.txt",  # MIT, with a sentence above it: for research only
}

# What is left out when a part is unpacked: with a slash at its end, a folder wherever it is; otherwise the end of a name.
WITHOUT = ["/tests/", "/torch/bin/", "/torch/include/", "/torch/share/", ".data/", ".lib"]

# The speakers as the corpus describes them in its speaker-info.txt.
SPEAKERS = """
F p231 Woman, English (South)
F p238 Woman, Northern Irish (Belfast)
F p249 Woman, Scottish (Aberdeen)
F p262 Woman, Scottish (Edinburgh)
F p280 Woman, from France
F p323 Woman, South African (Pretoria)
F p340 Woman, Irish (Dublin)
M p226 Man, English (Surrey)
M p274 Man, English (Essex)
M p311 Man, American (Iowa)
""".strip().splitlines()


def ask(url, method="GET"):
    return urllib.request.urlopen(urllib.request.Request(url, method=method, headers={"User-Agent": "SoundNation"}), timeout=60)


def read_json(url):
    with ask(url) as answer:
        return json.load(answer)


def get(cache, part):
    """The file of a part, downloaded unless the cache has it. Its size and hash are filled in, or checked if they are known."""
    file = cache / urllib.parse.unquote(part["url"].split("://")[1]).replace("/", "_")
    if not file.exists():
        print("getting", part["url"])
        with ask(part["url"]) as answer, open(file.with_suffix(".part"), "wb") as target:
            shutil.copyfileobj(answer, target, 1 << 20)
        file.with_suffix(".part").rename(file)
    with open(file, "rb") as content:
        found = {"size": file.stat().st_size, "sha256": hashlib.file_digest(content, "sha256").hexdigest()}
    for name, value in found.items():
        if part.setdefault(name, value) != value:
            sys.exit(f"{part['url']}: {name} is {value} and not {part[name]}")
    return file


def is_wanted(entry):
    name = "/" + entry.filename
    return not entry.is_dir() and not any(rule in name if rule.endswith("/") else name.endswith(rule) for rule in WITHOUT)


def pick_wheel(name, version):
    """The wheel of a package on PyPI that the engine's Python can use on Windows."""
    def fits(file):
        python, abi, system = file["filename"][:-len(".whl")].split("-")[-3:]
        return system == "any" and "py3" in python or system == "win_amd64" and (python == abi == "cp312" or abi == "abi3")

    files = read_json(f"https://pypi.org/pypi/{name}/{version}/json")["urls"]
    return next(file for file in files if file["packagetype"] == "bdist_wheel" and fits(file))


def torch_wheel(name):
    """A wheel with the hash that PyTorch's own index has for it."""
    index = ask(f"https://download.pytorch.org/whl/{CUDA}/{name}/").read().decode()
    file = f"{name}-{TORCH}%2B{CUDA}-cp312-cp312-win_amd64.whl"
    return {
        "url": f"https://download.pytorch.org/whl/{CUDA}/{file}",
        "sha256": re.search(re.escape(file) + "#sha256=([0-9a-f]{64})", index)[1],
    }


def hugging_face(repository, revision):
    """The files of a repository. Hugging Face has the hash of large ones only."""
    files = read_json(f"https://huggingface.co/api/models/{repository}/tree/{revision}?recursive=true")
    return {
        file["path"]: {
            "url": f"https://huggingface.co/{repository}/resolve/{revision}/{urllib.parse.quote(file['path'])}",
            "size": file["size"],
            **({"sha256": file["lfs"]["oid"]} if "lfs" in file else {}),
        }
        for file in files if file["type"] == "file"
    }


def make_engine_list(cache):
    # The largest one first: the disk is fullest while a part is there both packed and unpacked.
    parts = [
        {"name": "PyTorch", "version": f"{TORCH}+{CUDA}", "license": "BSD-3-Clause", **torch_wheel("torch"), "folder": SITE},
        {"name": "torchaudio", "version": f"{TORCH}+{CUDA}", "license": "BSD-2-Clause", **torch_wheel("torchaudio"), "folder": SITE},
        {"name": "Python", "version": PYTHON, "license": "PSF-2.0", "folder": "runtime",
         "url": f"https://www.python.org/ftp/python/{PYTHON}/python-{PYTHON}-embed-amd64.zip"},
    ]
    for line in PACKAGES:
        name, version, license = line.split(" ", 2)
        wheel = pick_wheel(name, version)
        parts.append({"name": name, "version": version, "license": license, "url": wheel["url"], "size": wheel["size"],
                      "sha256": wheel["digests"]["sha256"], "folder": SITE})
    for file in RVC_FILES:
        parts.append({"name": "RVC", "version": "2.3.260718", "license": "MIT", "file": file,
                      "url": f"https://raw.githubusercontent.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI/{RVC}/{file}"})
    weights = hugging_face("lj1995/VoiceConversionWebUI", WEIGHTS)
    for file, target in WEIGHT_FILES.items():
        parts.append({"name": "RVC", "version": "2.3.260718", "license": "MIT", **weights[file], "file": target})

    longest = 0
    for part in parts:
        file = get(cache, part)
        if "folder" in part:
            with zipfile.ZipFile(file) as archive:
                wanted = [entry for entry in archive.infolist() if is_wanted(entry)]
            part["unpacked"] = sum(entry.file_size for entry in wanted)
            longest = max(longest, *(len(path_in_engine(part, entry)) for entry in wanted))
    return {"id": f"rvc-2.3.260718-{CUDA}-1", "without": WITHOUT, "longestPath": longest, "parts": [order(part) for part in parts]}


def path_in_engine(part, entry):
    """The longest path that comes of an entry: Python writes a compiled copy of each script into a folder beside it."""
    folder, _, name = f"{part['folder']}/{entry.filename}".rpartition("/")
    return f"{folder}/__pycache__/{name[:-len('.py')]}.cpython-312.pyc" if name.endswith(".py") else f"{folder}/{name}"


def order(part):
    return {name: part[name] for name in ("name", "version", "license", "url", "size", "sha256", "folder", "unpacked", "file") if name in part}


def make_voice_list(cache):
    files = hugging_face("Nekochu/RVC-VCTK_Voice-sample", VOICES)
    voices = []
    for line in SPEAKERS:
        group, speaker, name = line.split(" ", 2)
        folder = f"{group}/{speaker}/rmvpe/" if any(path.startswith(f"{group}/{speaker}/rmvpe/") for path in files) else f"{group}/{speaker}/"
        inside = {path: file for path, file in files.items() if path.startswith(folder) and "/" not in path[len(folder):]}
        model, = (file for path, file in inside.items() if path.endswith(".pth"))
        index, = (file for path, file in inside.items() if path.endswith(".index"))
        voices.append({"speaker": speaker, "name": name, "model": model, "index": index})
    return {
        "origin": "RVC-VCTK_Voice-sample by Nekochu on Hugging Face, made from the CSTR VCTK Corpus of the University of Edinburgh, speaker {0}",
        "license": "The voice: Apache-2.0. The recordings it was made from: CC BY 4.0.",
        "voices": voices,
    }


def write(name, content):
    LISTS.mkdir(parents=True, exist_ok=True)
    (LISTS / name).write_text(json.dumps(content, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\r\n")


def read(name):
    return json.loads((LISTS / name).read_text(encoding="utf-8"))


def make_lists(cache):
    engine, voices = make_engine_list(cache), make_voice_list(cache)
    write("engine.json", engine)
    write("voices.json", voices)
    size = sum(part["size"] for part in engine["parts"])
    unpacked = sum(part.get("unpacked", part["size"]) for part in engine["parts"])
    print(f"The engine: {len(engine['parts'])} parts, {size:,} bytes to download, {unpacked:,} bytes unpacked.")


def check():
    files = read("engine.json")["parts"] + [voice[kind] for voice in read("voices.json")["voices"] for kind in ("model", "index")]
    failed = 0
    for file in files:
        try:
            with ask(file["url"], "HEAD") as answer:
                size = int(answer.headers["Content-Length"])
            problem = None if size == file["size"] else f"it has {size} bytes and not {file['size']}"
        except OSError as error:
            problem = str(error)
        if problem:
            failed += 1
            print(f"{file['url']}: {problem}")
    print(f"{len(files) - failed} of {len(files)} files are there.")
    sys.exit(failed > 0)


def make_engine(cache, folder):
    for part in read("engine.json")["parts"]:
        file = get(cache, part)
        if "file" in part:
            target = folder / part["file"]
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(file, target)
        else:
            with zipfile.ZipFile(file) as archive:
                archive.extractall(folder / part["folder"], [entry for entry in archive.infolist() if is_wanted(entry)])
    # The folders that Python looks in, and nothing else: no variable and no registry entry of this PC changes that.
    (folder / "runtime/python312._pth").write_text("python312.zip\n.\nLib\\site-packages\n")


if __name__ == "__main__":
    match sys.argv[1:]:
        case ["lists", cache]:
            make_lists(pathlib.Path(cache))
        case ["check"]:
            check()
        case ["engine", cache, folder]:
            make_engine(pathlib.Path(cache), pathlib.Path(folder))
        case _:
            sys.exit(__doc__)
