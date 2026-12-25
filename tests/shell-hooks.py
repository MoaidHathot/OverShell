"""Real interactive shells under a PTY: the same hooks used in WSL."""

import os
import fcntl
import pty
import re
import select
import subprocess
import tempfile
import termios
import time
from pathlib import Path


def check(name):
    hook = Path('src/OverShell.Core/Resources/integrations/overshell.' + name).resolve()
    mark = b'\033]133;B\007'
    with tempfile.TemporaryDirectory() as home:
        master, slave = pty.openpty()
        config = Path(home, '.' + name + 'rc')
        config.write_text(f"PS1='custom> '\nsource '{hook}'\nsource '{hook}'\n")
        env = dict(HOME=home, ZDOTDIR=home, PATH=os.environ['PATH'], TERM='xterm-256color', OVERSHELL_TAB_ID='fixture')
        def attach():
            os.setsid()
            fcntl.ioctl(0, termios.TIOCSCTTY, 0)

        # The runner's global zshrc may start a system completion wizard. Load
        # just this fixture's .zshrc and give ZLE a real controlling terminal.
        args = ['zsh', '-d', '-i'] if name == 'zsh' else ['bash', '--noprofile', '-i']
        process = subprocess.Popen(args, stdin=slave, stdout=slave, stderr=slave, env=env, preexec_fn=attach)
        os.close(slave)

        def prompt():
            data = b''
            deadline = time.monotonic() + 5
            while mark not in data:
                if not select.select([master], [], [], max(0, deadline - time.monotonic()))[0]:
                    raise AssertionError((name, data))
                data += os.read(master, 4096)
            assert b'custom>' in data, data
            return re.findall(rb'\033\]133;([ABCD](?:;\d+)?)\007', data)

        try:
            assert prompt() == [b'A', b'B']
            for line, status in [(b'echo hello', b'0'), (b'false', b'1'), (b'true', b'0')]:
                os.write(master, line + b'\n')
                marks = prompt()
                assert marks == [b'C', b'D;' + status, b'A', b'B'], (name, line, marks)
            print(f'{name}: prompt, output, success, failure and silent command passed')
        finally:
            process.terminate()
            os.close(master)
            if process.poll() is None:
                process.kill()
            process.wait(timeout=3)


for shell in ['bash', 'zsh']:
    check(shell)
