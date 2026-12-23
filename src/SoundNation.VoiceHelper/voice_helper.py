"""The process that changes a voice for SoundNation.

SoundNation starts it with the Python of the RVC engine, and talks to it through two pipes:

    python.exe -B voice_helper.py <the engine's folder> <handle of the requests> <handle of the answers>

It gets a voice, and then gives back a changed piece of audio for each piece that it gets. It opens no audio
device, no window and no network connection, and writes no file. It ends when its requests do.

A voice can be from anywhere. So this process gives back the right to read the user's files once it has loaded the
engine, and only then gets the files of a voice, already open. It reads them with read_voice() and Index and not with
what the engine has for that, which can be made to run a program that hides in such a file.

Changer.change() and Changer.prepare() follow start_vc() and audio_callback() of the engine's realtime_gui.py:

    Copyright (c) 2023 liujing04
    Copyright (c) 2023 源文雨
    Copyright (c) 2023 Ftps

    Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
    documentation files (the "Software"), to deal in the Software without restriction, including without limitation
    the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
    to permit persons to whom the Software is furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in all copies or substantial portions of
    the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
    THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
    AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
    CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
    IN THE SOFTWARE.

The rest is part of SoundNation: GPL-3.0-or-later, Copyright (c) the SoundNation contributors.
"""

import gc
import io
import json
import os
import pickle
import struct
import sys
import time
import types
import zipfile
from collections import OrderedDict

VERSION = 1

# A message is its kind, the length of its content, and the content. All numbers are little-endian.
HEADER = struct.Struct("<Bi")
MAX_CONTENT = 1 << 20

# To this process.
VOICE = 1     # JSON: the files of a voice, as handles of this process, and its settings
SETTINGS = 2  # JSON: other settings for the same voice
PIECE = 3     # its number, 1 if nothing before it may be remembered, and samples

# From this process.
HELLO = 1     # the version
STATE = 2     # JSON: "waiting" for a voice, "ready", "refused" (the voice) or "failed", and why
CHANGED = 3   # the number of the piece, how many milliseconds it took, and samples
LOG = 4       # a line of text

PIECE_HEAD = struct.Struct("<II")
CHANGED_HEAD = struct.Struct("<If")

SAMPLE_RATE = 48000
BLOCK = SAMPLE_RATE // 100  # 10 ms: what the engine and SoundNation count in
BLOCK_16K = 160


class Refused(Exception):
    """What was asked for cannot be done. The code is for SoundNation, the text for the log."""

    def __init__(self, code, text):
        super().__init__(text)
        self.code = code


class Pipes:
    """The messages from and to SoundNation."""

    def __init__(self, requests, answers):
        self._requests, self._answers = requests, answers

    def read(self):
        """The next message as (kind, content), or None when there will be no more."""
        header = self._requests.read(HEADER.size)
        if len(header) < HEADER.size:
            return None
        kind, length = HEADER.unpack(header)
        if not 0 <= length <= MAX_CONTENT:
            raise ValueError(f"a message of {length} bytes")
        content = self._requests.read(length)
        return (kind, content) if len(content) == length else None

    def write(self, kind, *parts):
        self._answers.write(b"".join((HEADER.pack(kind, sum(map(len, parts))), *parts)))
        self._answers.flush()

    def write_state(self, state, code=None, detail=None):
        self.write(STATE, json.dumps({"state": state, "code": code, "detail": detail}).encode())


class Log(io.TextIOBase):
    """Stands in for the console: each line that the engine prints becomes a message."""

    def __init__(self, pipes):
        super().__init__()
        self._pipes, self._line = pipes, ""

    def writable(self):
        return True

    def write(self, text):
        *lines, self._line = (self._line + text).split("\n")
        for line in lines:
            if line.strip():
                self._pipes.write(LOG, line.rstrip()[:2000].encode("utf-8", "replace"))
        return len(text)


def serve(pipes, changer):
    """Does what it is asked to until there are no more requests."""
    while (message := pipes.read()) is not None:
        kind, content = message
        if kind == PIECE:
            number, begins = PIECE_HEAD.unpack_from(content)
            started = time.perf_counter()
            samples = changer.change(memoryview(content)[PIECE_HEAD.size:], begins != 0)
            pipes.write(CHANGED, CHANGED_HEAD.pack(number, (time.perf_counter() - started) * 1000), samples)
        elif kind == VOICE:
            try:
                changer.load(json.loads(content))
            except Refused as refusal:
                pipes.write_state("refused", refusal.code, str(refusal))
            else:
                pipes.write_state("ready")
        elif kind == SETTINGS:
            changer.set(json.loads(content))
        else:
            raise ValueError(f"a message of the unknown kind {kind}")


def read_voice(file, make):
    """Reads the file of a voice, as torch.save() writes it: a zip file with a pickle and the numbers of each tensor.

    A pickle can name anything in Python and call it. This one gets nothing but what a voice needs.
    make(data type, bytes, offset, shape, steps) returns a tensor.
    """
    with zipfile.ZipFile(file) as archive:
        described = [name for name in archive.namelist() if name.endswith("/data.pkl")]
        if len(described) != 1:
            raise ValueError("not the file of a voice")
        folder = described[0][:-len("data.pkl")]
        if any(entry.compress_type != zipfile.ZIP_STORED for entry in archive.infolist()):
            raise ValueError("a compressed file, which could be far larger than it looks")

        def rebuild(storage, offset, shape, steps, *_):
            kind, name = storage
            return make(kind, archive.read(f"{folder}data/{name}"), offset, shape, steps)

        known = {("collections", "OrderedDict"): OrderedDict, ("torch._utils", "_rebuild_tensor_v2"): rebuild}
        known.update((("torch", f"{kind}Storage"), kind) for kind in ("Half", "Float", "Double", "Long"))

        class Unpickler(pickle.Unpickler):
            def find_class(self, module, name):
                if (module, name) not in known:
                    raise ValueError(f"it asks for {module}.{name}")
                return known[module, name]

            def persistent_load(self, description):
                _, kind, name, *_ = description
                return kind, name

        with archive.open(described[0]) as content:
            return Unpickler(content).load()


class Index:
    """The index of a voice, both as what the engine searches and as the rows that it then reads.

    The engine would keep all rows a second time, which can be gigabytes. This reads those that were found.
    """

    # Many indexes are stored with 1. Then too little is found for some pieces, and the engine leaves the index out.
    MIN_PROBES = 4
    NEIGHBOURS = 8

    def __init__(self, faiss, numpy, file, dimensions):
        """Reads the one kind of index that voices have, "IVF,Flat", as faiss.write_index() writes it."""
        self._file, self._numpy = file, numpy
        self._size = file.seek(0, os.SEEK_END)
        file.seek(0)

        def expect(is_right):
            if not is_right:
                raise ValueError("not an index that a voice can have")

        def header(kind):
            expect(file.read(4) == kind)
            width, count, _, _, _, metric = self._take("<iqqq?i")
            expect(width == dimensions and metric == 1)
            return count

        rows = header(b"IwFl")
        lists, probes = self._take("<QQ")
        header(b"IxF2")
        centers = self._array("<f4")
        expect(0 < lists <= 1 << 20 and len(centers) == lists * dimensions)
        expect(self._take("<b")[0] in (0, 1))
        self._array("<i8")
        bytes_per_row = 4 * dimensions
        expect(file.read(4) == b"ilar" and self._take("<QQ") == (lists, bytes_per_row))
        kind = file.read(4)
        sizes = self._array("<u8")
        if kind == b"sprs":
            filled, sizes = sizes.reshape(-1, 2), numpy.zeros(lists, numpy.uint64)
            expect((filled[:, 0] < lists).all())
            sizes[filled[:, 0]] = filled[:, 1]
        else:
            expect(kind == b"full" and len(sizes) == lists)
        expect(self.NEIGHBOURS <= rows < 1 << 31 and (sizes <= rows).all() and int(sizes.sum()) == rows)

        self._centers = faiss.IndexFlatL2(dimensions)
        self._centers.add(centers.reshape(lists, dimensions))
        self._index = faiss.IndexIVFFlat(self._centers, dimensions, lists, faiss.METRIC_L2)
        self._index.is_trained = True
        first = 0
        for number, size in enumerate(map(int, sizes)):
            if size > 0:
                content = self._numbers("<u1", size * bytes_per_row)
                self._numbers("<i8", size)  # what the file calls the rows; here each is called by its place
                names = numpy.arange(first, first + size, dtype=numpy.int64)
                self._index.invlists.add_entries(number, size, faiss.swig_ptr(names), faiss.swig_ptr(content))
                first += size
        self._index.ntotal = rows
        self._index.nprobe = min(lists, max(min(probes, 64), self.MIN_PROBES))
        self._index.make_direct_map()
        self._file = None

    def search(self, vectors, k):
        return self._index.search(vectors, k)

    def __getitem__(self, ids):
        return self._index.reconstruct_batch(ids.ravel()).reshape(ids.shape + (self._index.d,))

    def _take(self, layout):
        return struct.unpack(layout, self._file.read(struct.calcsize(layout)))

    def _array(self, kind):
        return self._numbers(kind, self._take("<Q")[0])

    def _numbers(self, kind, count):
        kind = self._numpy.dtype(kind)
        size = count * kind.itemsize
        if size > self._size - self._file.tell():
            raise ValueError("it ends too early")
        return self._numpy.frombuffer(self._file.read(size), kind)


class Changer:
    """The engine with one voice."""

    def __init__(self, folder):
        os.environ.update(
            OPENBLAS_NUM_THREADS="1",  # these two as in realtime_gui.py
            OMP_NUM_THREADS="4",
            CUDA_CACHE_DISABLE="1",  # it is a folder of the user
        )
        os.chdir(folder)
        sys.path.insert(0, folder)
        sys.argv = sys.argv[:1]  # the engine reads them
        repair_random_numbers()
        sys.modules["numba"] = stand_in_for_numba()

        import faiss
        import numpy
        import torch
        import torch.nn.functional
        from torchaudio.transforms import Resample

        if not torch.cuda.is_available():
            raise Refused("graphics-card", "There is no graphics card that the engine can use.")

        from configs.config import Config
        from infer import rtrvc
        from tools import cuda_graph

        self._config = Config()
        self._device = self._config.device
        if not self._device.startswith("cuda"):
            raise Refused("graphics-card", "The graphics card is too old or has too little memory.")

        self._faiss, self._numpy, self._torch, self._resample = faiss, numpy, torch, Resample
        self._rtrvc, self._graphs = rtrvc, cuda_graph
        rtrvc.printt = lambda *_: None  # it would report on every piece whose index search found too little
        self._rvc = None

        # Whatever the engine loads only when it needs it, it cannot load later on. So it works once with a voice of
        # random numbers, which also takes the time that the first piece needs more.
        voice = self._make_voice()
        self._rvc = rtrvc.RVC(0, 0.0, io.BytesIO(voice), None, 0, self._config, None)
        if getattr(self._rvc, "net_g", None) is None:
            raise Refused("engine", "The engine did not start.")
        index = faiss.IndexIVFFlat(faiss.IndexFlatL2(768), 768, 1, faiss.METRIC_L2)
        rows = numpy.random.default_rng(0).random((40, 768), numpy.float32)
        index.train(rows)
        index.add(rows)
        self._load(io.BytesIO(voice), io.BytesIO(faiss.serialize_index(index).tobytes()), {"indexRate": 0.5, "volumeRate": 0.5})
        self.change(bytes(4 * self._piece), True)

    def load(self, order):
        """Takes another voice. If it is refused, none can be used until the next one was taken."""
        model = open_shared(order["model"])
        index = open_shared(order["index"]) if order.get("index") else None
        try:
            self._load(model, index, order)
        finally:
            model.close()
            if index is not None:
                index.close()

    def set(self, settings):
        """Changes how the voice sounds, from the next piece on."""
        self._rvc.f0_up_key = float(settings.get("pitch", 0))
        self._rvc.formant_shift = float(settings.get("formant", 0))
        self._rvc.index_rate = float(settings.get("indexRate", 0)) if hasattr(self._rvc, "index") else 0
        self._volume_rate = float(settings.get("volumeRate", 1))

    def change(self, samples, begins):
        """Turns a piece of a voice into another voice.

        What comes back was said up to 160 ms before what went in: the crossfade has to know what comes next.
        """
        torch, zc = self._torch, BLOCK
        if len(samples) != 4 * self._piece:
            raise ValueError(f"a piece of {len(samples)} bytes")
        if begins:
            self._forget()
        piece = torch.frombuffer(bytearray(samples), dtype=torch.float32).to(self._device)
        self._input[:-self._piece] = self._input[self._piece:].clone()
        self._input[-self._piece:] = piece
        self._input_16k[:-self._piece_16k] = self._input_16k[self._piece_16k:].clone()
        self._input_16k[-self._piece_16k - BLOCK_16K:] = self._graphs.run_cuda_graph(
            self._to_16k, "input", self._to_16k, self._input[-self._piece - 2 * zc:])[BLOCK_16K:]

        voice = self._rvc.infer(self._input_16k, self._piece_16k, self._history // zc, self._answer // zc, "rmvpe")
        if self._from_voice is not None:
            voice = self._graphs.run_cuda_graph(self._from_voice, "output", self._from_voice, voice)
        if self._volume_rate < 1:
            # As loud as what was said: all of the way at 0, none of it at 1.
            said = self._loudness(self._input[self._history:self._history + voice.shape[0]])
            made = self._loudness(voice).clamp(min=1e-3)
            voice = voice * torch.pow(said / made, 1 - self._volume_rate)

        # It begins where it goes on best from the end of the piece before.
        fade, search = self._fade, zc
        start = voice[None, None, :fade + search]
        conv1d = torch.nn.functional.conv1d
        likeness = conv1d(start, self._tail[None, None, :]) / torch.sqrt(conv1d(start ** 2, self._ones) + 1e-8)
        voice = voice[int(torch.argmax(likeness[0, 0])):].clone()
        voice[:fade] = voice[:fade] * self._fade_in + self._tail * (1 - self._fade_in)
        self._tail[:] = voice[self._piece:self._piece + fade]
        return voice[:self._piece].cpu().numpy().astype("<f4").tobytes()

    def _load(self, model, index, order):
        torch, rvc = self._torch, self._rvc
        try:
            net, rate, version, pitched = self._make_net(read_voice(model, self._make_tensor))
        except torch.cuda.OutOfMemoryError:
            raise
        except Exception as error:  # whatever is wrong with a file, and that can be anything
            raise Refused("voice", f"The voice cannot be used: {describe(error)}") from error
        try:
            index = None if index is None else Index(self._faiss, self._numpy, index, 256 if version == "v1" else 768)
        except Exception as error:
            raise Refused("index", f"The index cannot be used: {describe(error)}") from error

        self._graphs.clear_cuda_graph_cache(rvc.net_g)
        rvc.net_g = net
        rvc.tgt_sr, rvc.if_f0, rvc.version = rate, pitched, version
        rvc.resample_kernel.clear()  # it keeps them by the rate they start from, whatever rate they lead to
        if index is None:
            for name in ("index", "big_npy"):
                rvc.__dict__.pop(name, None)
        else:
            rvc.index = rvc.big_npy = index
        self.set(order)
        self._prepare(rate, int(order.get("piece", 25)), int(order.get("crossfade", 15)), int(order.get("history", 400)))
        gc.collect()
        torch.cuda.empty_cache()

        # The first pieces of a voice take longer, so they are not anybody's. They also show whether it works: what a file says
        # about a voice need not fit the voice.
        try:
            for _ in range(2):
                self.change(bytes(4 * self._piece), True)
        except torch.cuda.OutOfMemoryError:
            raise
        except Exception as error:
            raise Refused("voice", f"The voice does not work: {describe(error)}") from error
        self._forget()

    def _make_net(self, content):
        """As get_synthesizer() of the engine, but nothing may be missing."""
        from infer.module import models

        config, weights = list(content["config"]), content["weight"]
        version, pitched, rate = content.get("version", "v1"), content.get("f0", 1), config[-1]
        if rate not in (32000, 40000, 48000) or version not in ("v1", "v2") or pitched not in (0, 1):
            raise ValueError(f"version {version}, {rate} Hz, pitch {pitched}")
        config[-3] = weights["emb_g.weight"].shape[0]
        name = f"SynthesizerTrnMs{256 if version == 'v1' else 768}NSFsid"
        net = getattr(models, name)(*config, is_half=False) if pitched else getattr(models, name + "_nono")(*config)
        del net.enc_q  # only training needs it
        if missing := net.load_state_dict(weights, strict=False).missing_keys:
            raise ValueError(f"{len(missing)} parts are missing, such as {missing[0]}")
        net = net.float().eval().to(self._device)
        net.remove_weight_norm()
        return net.half() if self._rvc.is_half else net, rate, version, pitched

    def _make_tensor(self, kind, content, offset, shape, steps):
        numbers = self._numpy.frombuffer(content, {"Half": "<f2", "Float": "<f4", "Double": "<f8", "Long": "<i8"}[kind])
        size, last = 1, offset
        for length, step in zip(shape, steps, strict=True):
            size, last = size * length, last + (length - 1) * step
        if min((offset, *shape, *steps)) < 0 or size > len(numbers) or (size > 0 and last >= len(numbers)):
            raise ValueError("a tensor that is larger than its content")
        return self._torch.from_numpy(numbers.copy()).as_strided(shape, steps, offset).clone()

    def _prepare(self, rate, piece, crossfade, history):
        """Makes room for pieces of this length. All three are in blocks."""
        torch, device = self._torch, self._device
        if not (1 <= piece <= 50 and 4 <= crossfade <= 50 and 10 <= history <= 1000):
            raise Refused("settings", f"A piece of {piece}, a crossfade of {crossfade} and a history of {history} blocks.")
        self._piece, self._piece_16k = piece * BLOCK, piece * BLOCK_16K
        self._history = history * BLOCK
        self._fade = 4 * BLOCK
        self._answer = self._piece + self._fade + BLOCK
        blocks = history + crossfade + 1 + piece
        self._input = torch.zeros(blocks * BLOCK, device=device)
        self._input_16k = torch.zeros(blocks * BLOCK_16K, device=device)
        self._tail = torch.zeros(self._fade, device=device)
        self._ones = torch.ones(1, 1, self._fade, device=device)
        self._fade_in = torch.sin(0.5 * torch.pi * torch.linspace(0, 1, self._fade, device=device)) ** 2
        self._to_16k = self._resample(SAMPLE_RATE, 16000, dtype=torch.float32).to(device)
        self._from_voice = None if rate == SAMPLE_RATE else self._resample(rate, SAMPLE_RATE, dtype=torch.float32).to(device)

    def _forget(self):
        for buffer in (self._input, self._input_16k, self._tail, self._rvc.cache_pitch, self._rvc.cache_pitchf):
            buffer.zero_()

    def _loudness(self, samples):
        """How loud each sample's surroundings of 40 ms are, as librosa's rms() with a step of 10 ms."""
        functional = self._torch.nn.functional
        windows = functional.pad(samples, (2 * BLOCK, 2 * BLOCK)).unfold(0, 4 * BLOCK, BLOCK)
        rms = windows.square().mean(dim=1).sqrt()
        return functional.interpolate(rms[None, None], size=samples.shape[0] + 1, mode="linear", align_corners=True)[0, 0, :-1]

    def _make_voice(self):
        """The file of a voice that was never trained."""
        from infer.module.models import SynthesizerTrnMs768NSFsid

        with open("configs/v2/48k.json", encoding="utf-8") as file:
            described = json.load(file)
        model, data = described["model"], described["data"]
        names = ("inter_channels", "hidden_channels", "filter_channels", "n_heads", "n_layers", "kernel_size", "p_dropout", "resblock",
                 "resblock_kernel_sizes", "resblock_dilation_sizes", "upsample_rates", "upsample_initial_channel",
                 "upsample_kernel_sizes", "spk_embed_dim", "gin_channels")
        config = [data["filter_length"] // 2 + 1, described["train"]["segment_size"] // data["hop_length"],
                  *(model[name] for name in names), data["sampling_rate"]]
        net = SynthesizerTrnMs768NSFsid(*config, is_half=False)
        file = io.BytesIO()
        self._torch.save({"weight": net.state_dict(), "config": config, "f0": 1, "version": "v2"}, file)
        return file.getvalue()


def describe(error):
    lines = str(error).strip().splitlines()
    return f"{type(error).__name__}: {lines[0][:300] if lines else ''}"


def repair_random_numbers():
    """Python asks Windows for random numbers in a way that a process with so few rights may not use."""
    try:
        os.urandom(1)
    except OSError:
        import ctypes
        import random

        fill = ctypes.WinDLL("bcryptprimitives").ProcessPrng

        def urandom(size):
            buffer = ctypes.create_string_buffer(size)
            fill(buffer, ctypes.c_size_t(size))
            return buffer.raw

        os.urandom = random._urandom = urandom


def stand_in_for_numba():
    """numba compiles parts of librosa that nothing here uses. That takes 10 seconds, or a folder it can write to."""
    def leave(*arguments, **options):
        return arguments[0] if len(arguments) == 1 and callable(arguments[0]) and not options else lambda function: function

    module = types.ModuleType("numba")
    for name in ("jit", "njit", "vectorize", "guvectorize", "stencil"):
        setattr(module, name, leave)
    module.prange = range
    return module


def give_back_rights():
    """See LendRights in WorkerProcess.cs: only the first thread has them, and this is that thread."""
    import ctypes

    if not ctypes.WinDLL("advapi32").RevertToSelf():
        raise OSError("The rights could not be given back.")


def open_shared(handle):
    """A file that SoundNation has opened, for reading."""
    import msvcrt

    return os.fdopen(msvcrt.open_osfhandle(int(handle), os.O_RDONLY | os.O_BINARY), "rb")


def main(folder, requests, answers):
    import msvcrt

    pipes = Pipes(open_shared(requests), os.fdopen(msvcrt.open_osfhandle(int(answers), os.O_BINARY), "wb"))
    sys.stdout = sys.stderr = Log(pipes)
    pipes.write(HELLO, bytes([VERSION]))
    try:
        changer = Changer(folder)
        give_back_rights()
        gc.collect()
        gc.freeze()
        pipes.write_state("waiting")
        serve(pipes, changer)
    except BrokenPipeError:
        return 0
    except Exception as error:
        import traceback

        traceback.print_exc()
        code = "memory" if type(error).__name__ == "OutOfMemoryError" or isinstance(error, MemoryError) else getattr(error, "code", "engine")
        pipes.write_state("failed", code, describe(error))
        return 1
    return 0


if __name__ == "__main__":
    # Without waiting for what the engine may still do. Everything was written.
    os._exit(main(*sys.argv[1:]))
