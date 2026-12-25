"""Local cooperative test process. The command and outcome stay in the private fixture directory."""
import base64
import ctypes
from ctypes import wintypes
import hashlib
import json
import os
import pathlib
import sys
import time

token = os.environ.pop('OSC7577_TOKEN')
assert 22 <= len(token) <= 64 and 'OSC7577_TOKEN' not in os.environ.get('WSLENV', '')
args = [sys.executable, '-B', str(pathlib.Path(__file__).resolve()), 'resume', 'one space', '', '%TEMP%', 'argument "quoted"', 'end\\']
if sys.argv[1] == 'resume':
    assert sys.argv[2:] == args[4:], sys.argv
    pathlib.Path('resumed.json').write_text(json.dumps({'pid': os.getpid(), 'cwd': os.getcwd(), 'args': sys.argv[2:]}))
else:
    def encoded(s):
        return base64.b64encode(s.encode()).decode()

    k = ctypes.WinDLL('kernel32')
    k.GetStdHandle.restype = wintypes.HANDLE
    out = wintypes.HANDLE(k.GetStdHandle(-11))
    mode = wintypes.DWORD()
    assert k.GetConsoleMode(out, ctypes.byref(mode)) and k.SetConsoleMode(out, mode.value | 4)
    def report(data):
        body = f'pid={os.getpid()}:time={int(time.time())}:' + data
        mac = hashlib.sha256(f'{body}:{token}'.encode()).hexdigest()
        print(f'\x1b]7577;{body}:mac={mac}\x1b\\', end='', flush=True)

    command = 'argv=' + ','.join(map(encoded, args)) + ':cwd=' + encoded(os.getcwd())
    report(command)
    if sys.argv[1] == 'clear':
        while not pathlib.Path('clear-now').exists():
            time.sleep(0.05)
        report('clear=1')
    if sys.argv[1] == 'exit':
        while not pathlib.Path('exit-now').exists():
            time.sleep(0.05)
        sys.exit(0)
input('Program resume test is running. ')
