"""Tests of voice_helper.py. They need no engine and no graphics card:

    python -m unittest discover tests/SoundNation.VoiceHelper.Tests

Those of the index and of tensors run only where numpy, faiss and torch are, as in the engine's Python.
"""

import io
import json
import os
import pickle
import struct
import sys
import types
import unittest
import unittest.mock
import zipfile
from collections import OrderedDict

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "src", "SoundNation.VoiceHelper"))
import voice_helper  # noqa: E402

try:
    import faiss
    import numpy
    import torch
except ImportError:
    faiss = None


def message(kind, content):
    return voice_helper.HEADER.pack(kind, len(content)) + content


def piece(number, begins, samples):
    return message(voice_helper.PIECE, voice_helper.PIECE_HEAD.pack(number, begins) + samples)


def answers(stream):
    """The messages in what was written, as (kind, content)."""
    pipes, found = voice_helper.Pipes(io.BytesIO(stream.getvalue()), None), []
    while (answer := pipes.read()) is not None:
        found.append(answer)
    return found


class FakeChanger:
    def __init__(self):
        self.calls = []

    def load(self, order):
        self.calls.append(("load", order))
        if order.get("model") == 13:
            raise voice_helper.Refused("voice", "Not that one.")

    def set(self, settings):
        self.calls.append(("set", settings))

    def change(self, samples, begins):
        self.calls.append(("change", bytes(samples), begins))
        return bytes(samples)[::-1]


class ServeTests(unittest.TestCase):
    def serve(self, *requests):
        written, changer = io.BytesIO(), FakeChanger()
        voice_helper.serve(voice_helper.Pipes(io.BytesIO(b"".join(requests)), written), changer)
        return answers(written), changer.calls

    def test_each_piece_is_answered_with_its_number(self):
        found, calls = self.serve(piece(7, 1, b"abcd"), piece(8, 0, b"efgh"))
        self.assertEqual([("change", b"abcd", True), ("change", b"efgh", False)], calls)
        self.assertEqual([voice_helper.CHANGED] * 2, [kind for kind, _ in found])
        self.assertEqual([7, 8], [voice_helper.CHANGED_HEAD.unpack_from(content)[0] for _, content in found])
        self.assertEqual([b"dcba", b"hgfe"], [content[voice_helper.CHANGED_HEAD.size:] for _, content in found])

    def test_a_voice_is_ready_or_refused_and_the_next_one_is_taken(self):
        voices = [message(voice_helper.VOICE, json.dumps({"model": number}).encode()) for number in (13, 14)]
        found, calls = self.serve(*voices, message(voice_helper.SETTINGS, b'{"pitch": 3}'))
        self.assertEqual([voice_helper.STATE] * 2, [kind for kind, _ in found])
        self.assertEqual({"state": "refused", "code": "voice", "detail": "Not that one."}, json.loads(found[0][1]))
        self.assertEqual("ready", json.loads(found[1][1])["state"])
        self.assertEqual(("set", {"pitch": 3}), calls[-1])

    def test_it_ends_with_its_requests_also_in_the_middle_of_one(self):
        whole = piece(1, 1, b"abcd")
        for length in range(len(whole)):
            self.assertEqual(([], []), self.serve(whole[:length]))

    def test_what_is_no_message_is_an_error(self):
        for request in (message(99, b""), voice_helper.HEADER.pack(voice_helper.PIECE, -1), voice_helper.HEADER.pack(voice_helper.PIECE, 1 << 30)):
            with self.assertRaises(ValueError):
                self.serve(request)

    def test_each_printed_line_is_a_message(self):
        written = io.BytesIO()
        print("one\n\ntwo", "three\nfo", end="ur\nrest", file=voice_helper.Log(voice_helper.Pipes(None, written)))
        self.assertEqual([(voice_helper.LOG, line) for line in (b"one", b"two three", b"four")], answers(written))


class Named:
    """Pickles as a name that Python would look up and call."""

    def __init__(self, module, name, *arguments):
        self.module, self.name, self.arguments = module, name, arguments


class Storage:
    def __init__(self, kind, name):
        self.kind, self.name = kind, name


class Function:
    def __init__(self, module, name):
        self.module, self.name = module, name

    def __call__(self):
        raise AssertionError


class Writer(pickle._Pickler):
    """Writes a pickle as torch.save() does, without torch."""

    dispatch = pickle._Pickler.dispatch.copy()

    def persistent_id(self, item):
        return ("storage", Function("torch", item.kind + "Storage"), item.name, "cpu", 4) if isinstance(item, Storage) else None

    def save_function(self, item):
        self.write(pickle.GLOBAL + f"{item.module}\n{item.name}\n".encode())

    def save_named(self, item):
        self.save_function(item)
        self.save(item.arguments)
        self.write(pickle.REDUCE)

    dispatch[Function], dispatch[Named] = save_function, save_named


def tensor(kind="Half", name="0", offset=0, shape=(2, 1), steps=(1, 1)):
    return Named("torch._utils", "_rebuild_tensor_v2", Storage(kind, name), offset, shape, steps, False, OrderedDict())


def voice(content, compression=zipfile.ZIP_STORED, **files):
    described, file = io.BytesIO(), io.BytesIO()
    Writer(described, 2).dump(content)
    with zipfile.ZipFile(file, "w", compression) as archive:
        archive.writestr("voice/data.pkl", described.getvalue())
        for name, numbers in files.items():
            archive.writestr("voice/data/" + name.removeprefix("_"), numbers)
    file.seek(0)
    return file


class VoiceFileTests(unittest.TestCase):
    def read(self, file):
        return voice_helper.read_voice(file, lambda *arguments: arguments)

    def test_a_voice_is_read(self):
        content = self.read(voice({"weight": OrderedDict(a=tensor(), b=tensor("Float", "1", 3)), "config": [1, "x", [2.5]], "f0": 1}, _0=b"1234", _1=b"56"))
        self.assertEqual(("Half", b"1234", 0, (2, 1), (1, 1)), content["weight"]["a"])
        self.assertEqual(("Float", b"56", 3, (2, 1), (1, 1)), content["weight"]["b"])
        self.assertEqual(([1, "x", [2.5]], 1), (content["config"], content["f0"]))

    def test_nothing_that_a_voice_does_not_need_is_ever_called(self):
        marker = "SOUNDNATION_TEST_WAS_HERE"
        for module, name, *arguments in (
                ("os", "putenv", marker, "1"), ("nt", "system", "exit"), ("builtins", "eval", f"__import__('os').environ.setdefault('{marker}', '1')"),
                ("builtins", "getattr", "", "join"), ("torch", "load", "x"), ("torch._utils", "_rebuild_parameter", 1), ("collections", "Counter"),
                ("torch", "Half", 1), ("torch._utils", "_rebuild_tensor_v2.__globals__", 1), ("voice_helper", "main", "", 0, 0)):
            with self.assertRaisesRegex(ValueError, "it asks for"):
                self.read(voice({"weight": Named(module, name, *arguments)}))
        self.assertNotIn(marker, os.environ)

    def test_other_files_are_refused(self):
        for content in (b"", b"not a voice", b"PK\x03\x04" + bytes(100)):
            with self.assertRaises(zipfile.BadZipFile):
                self.read(io.BytesIO(content))
        with self.assertRaises(KeyError):
            self.read(voice({"weight": tensor(name="9")}))
        with self.assertRaisesRegex(ValueError, "compressed"):
            self.read(voice({"weight": tensor()}, zipfile.ZIP_DEFLATED, _0=bytes(10000)))
        empty = io.BytesIO()
        zipfile.ZipFile(empty, "w").close()
        with self.assertRaisesRegex(ValueError, "not the file of a voice"):
            self.read(empty)


class TrialTests(unittest.TestCase):
    """What becomes of a voice that can be read, but does not work."""

    class OutOfMemory(Exception):
        pass

    def load(self, error):
        def change(*_):
            raise error

        changer = object.__new__(voice_helper.Changer)
        changer._torch = types.SimpleNamespace(cuda=types.SimpleNamespace(OutOfMemoryError=self.OutOfMemory, empty_cache=lambda: None))
        changer._graphs = types.SimpleNamespace(clear_cuda_graph_cache=lambda _: None)
        changer._rvc = types.SimpleNamespace(net_g=None, resample_kernel={})
        changer._make_net = lambda _: (None, 48000, "v2", 1)
        changer._prepare = lambda *_: setattr(changer, "_piece", 480)
        changer.change = change
        with unittest.mock.patch.object(voice_helper, "read_voice"):
            changer._load(None, None, {})

    def test_it_is_refused(self):
        with self.assertRaisesRegex(voice_helper.Refused, "does not work: RuntimeError: sizes") as refusal:
            self.load(RuntimeError("sizes"))
        self.assertEqual("voice", refusal.exception.code)

    def test_too_little_memory_is_not_the_voices_fault(self):
        with self.assertRaises(self.OutOfMemory):
            self.load(self.OutOfMemory())


@unittest.skipIf(faiss is None, "needs the engine's Python")
class EngineFileTests(unittest.TestCase):
    def setUp(self):
        self.changer = object.__new__(voice_helper.Changer)
        self.changer._numpy, self.changer._torch = numpy, torch

    def test_a_voice_of_torch_is_read_as_torch_reads_it(self):
        saved = {"weight": OrderedDict(a=torch.randn(3, 4).half(), b=torch.randn(5), c=torch.randn(4, 6)[1:3, ::2], d=torch.zeros(0, 2), e=torch.tensor(2.5)), "sr": "48k"}
        file = io.BytesIO()
        torch.save(saved, file)
        content = voice_helper.read_voice(file, self.changer._make_tensor)
        self.assertEqual("48k", content["sr"])
        for name, expected in saved["weight"].items():
            self.assertTrue(torch.equal(expected, content["weight"][name]), name)
            self.assertEqual(expected.dtype, content["weight"][name].dtype)

    def test_a_tensor_cannot_reach_beyond_its_numbers(self):
        numbers = bytes(4 * 12)
        self.assertEqual((3, 4), tuple(self.changer._make_tensor("Float", numbers, 0, (3, 4), (4, 1)).shape))
        for offset, shape, steps in ((1, (3, 4), (4, 1)), (-1, (3,), (1,)), (0, (3, 5), (4, 1)), (0, (13,), (1,)), (0, (13,), (0,)), (0, (3,), (6,)),
                                     (0, (3, -4), (4, 1)), (11, (2,), (-1,)), (1 << 62, (1,), (1,)), (0, (2, 2), (1,))):
            with self.assertRaises(ValueError):
                self.changer._make_tensor("Float", numbers, offset, shape, steps)

    @staticmethod
    def index(rows, lists=8, width=16, probes=1):
        index = faiss.index_factory(width, f"IVF{lists},Flat")
        index.train(rows)
        index.add(rows)
        index.nprobe = probes
        return index

    def test_an_index_finds_what_faiss_finds(self):
        rows = numpy.random.default_rng(1).random((400, 16), numpy.float32)
        for lists, probes in ((8, 4), (8, 1), (300, 8), (1, 1)):
            original = self.index(rows, lists, probes=probes)
            index = voice_helper.Index(faiss, numpy, io.BytesIO(faiss.serialize_index(original).tobytes()), 16)
            original.nprobe = min(lists, max(probes, voice_helper.Index.MIN_PROBES))
            distances, names = original.search(rows[:50] + 0.01, 3)
            found, places = index.search(rows[:50] + 0.01, 3)
            numpy.testing.assert_array_equal(distances, found)
            # The rows have other names, but are the same rows.
            numpy.testing.assert_array_equal(rows[names], index[places])

    def test_a_damaged_index_is_refused_whatever_is_wrong_with_it(self):
        rows = numpy.random.default_rng(1).random((40, 16), numpy.float32)
        content = faiss.serialize_index(self.index(rows)).tobytes()
        self.assertRaises(ValueError, voice_helper.Index, faiss, numpy, io.BytesIO(content), 768)
        self.assertRaises(ValueError, voice_helper.Index, faiss, numpy, io.BytesIO(faiss.serialize_index(faiss.IndexFlatL2(16)).tobytes()), 16)
        for length in range(0, len(content), 7):
            with self.assertRaises((ValueError, struct.error), msg=length):
                voice_helper.Index(faiss, numpy, io.BytesIO(content[:length]), 16)
        # All that is not a number of a row, a center or a name of a row says how large something is.
        random = numpy.random.default_rng(2)
        beginning, sizes = 110, content.index(b"full")
        for at in [*range(beginning), *range(sizes - 30, sizes + 12 + 8 * 8)]:
            for value in {0, 1, 0x7F, 0xFF, int(random.integers(256))} - {content[at]}:
                changed = bytearray(content)
                changed[at] = value
                try:
                    voice_helper.Index(faiss, numpy, io.BytesIO(bytes(changed)), 16).search(rows[:3], 8)
                except (ValueError, struct.error):
                    pass


if __name__ == "__main__":
    unittest.main()
