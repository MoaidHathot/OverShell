"""Synthetic interactive program run by the private-desktop Windows fixture."""
import base64
import ctypes as C
from ctypes import wintypes as W
import re
import sys
import time


class Key(C.Structure):
    _fields_ = [('type', W.WORD), ('pad', W.WORD), ('down', W.BOOL), ('repeat', W.WORD),
                ('vk', W.WORD), ('scan', W.WORD), ('ch', W.WCHAR), ('flags', W.DWORD)]


def write(data):
    sys.stdout.write(data)
    sys.stdout.flush()


def query():
    # Probe and sentinel deliberately in one write. A duplicate or late answer
    # would be seen as typed text by a TUI and must fail this test.
    write('\x1b]7501;?\x1b\\\x1b[c')
    keys, n = (Key * 128)(), W.DWORD()
    deadline = time.monotonic() + 2
    text = ''
    while time.monotonic() < deadline and not text.endswith('c'):
        if k.WaitForSingleObject(stdin, 25) != 0:
            continue
        k.ReadConsoleInputW(stdin, keys, len(keys), C.byref(n))
        text += ''.join(key.ch for key in keys[:n.value] if key.type == 1 and key.down and key.ch != '\0')
    if not re.fullmatch(r'\x1b\]7501;\?[^\x1b\x07]*(?:\x1b\\|\x07)\x1b\[\?[0-9;]+c', text):
        raise RuntimeError('expected a single status reply, then DA1: ' + repr(text))


def report(state, message):
    msg = base64.b64encode(message.encode()).decode()
    write(f'\x1b]7501;app=checkout:state={state}:msg={msg}\x1b\\')


k = C.WinDLL('kernel32')
k.GetStdHandle.restype = W.HANDLE
stdin, stdout = W.HANDLE(k.GetStdHandle(-10)), W.HANDLE(k.GetStdHandle(-11))
imode, omode = W.DWORD(), W.DWORD()
assert k.GetConsoleMode(stdin, C.byref(imode)) and k.GetConsoleMode(stdout, C.byref(omode))
try:
    assert k.SetConsoleMode(stdout, omode.value | 4)
    assert k.SetConsoleMode(stdin, 0x200)
    for _ in range(5):
        query()
finally:
    k.SetConsoleMode(stdin, imode)

report('working:progress=63', 'Running checkout tests')
input('Suite 1 of 2. Press Enter to review. ')
report('blocked:kind=permission:progress=80', 'Publish the test report?')
input('Preview only. Press Enter to finish. ')
report('done', 'Report ready')
k.SetConsoleMode(stdout, omode)
