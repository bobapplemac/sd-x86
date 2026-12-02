"""Small independent Telnet client for the isolated guest acceptance tests."""

import socket
import time


IAC, SE, SB, WILL, WONT, DO, DONT = 255, 240, 250, 251, 252, 253, 254
ECHO, SUPPRESS_GO_AHEAD = 1, 3


class Console:
    def __init__(self, connection):
        self.connection = connection
        self.pending = bytearray()
        self.text = bytearray()

    def receive(self, data):
        self.pending.extend(data)
        while self.pending:
            control = self.pending.find(IAC)
            if control < 0:
                self.text.extend(self.pending)
                self.pending.clear()
                return
            self.text.extend(self.pending[:control])
            del self.pending[:control]
            if len(self.pending) < 2:
                return
            command = self.pending[1]
            if command == SB:
                end = self.pending.find(bytes((IAC, SE)), 2)
                if end < 0:
                    return
                del self.pending[:end + 2]
                continue
            if command in (WILL, WONT, DO, DONT):
                if len(self.pending) < 3:
                    return
                option = self.pending[2]
                if command == WILL:
                    reply = DO if option in (ECHO, SUPPRESS_GO_AHEAD) else DONT
                    self.connection.sendall(bytes((IAC, reply, option)))
                elif command == DO:
                    reply = WILL if option == SUPPRESS_GO_AHEAD else WONT
                    self.connection.sendall(bytes((IAC, reply, option)))
                del self.pending[:3]
                continue
            if command == IAC:
                self.text.append(IAC)
            del self.pending[:2]

    def await_text(self, marker, timeout):
        deadline = time.monotonic() + timeout
        while marker not in self.text:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise TimeoutError(f"Telnet did not reach {marker!r}")
            self.connection.settimeout(remaining)
            data = self.connection.recv(4096)
            if not data:
                raise RuntimeError(f"Telnet closed before {marker!r}")
            self.receive(data)
            if len(self.pending) > 4096 or len(self.text) > 65536:
                raise RuntimeError("Unexpectedly large Telnet negotiation or response")
        end = self.text.index(marker) + len(marker)
        del self.text[:end]

    def send(self, data):
        self.connection.sendall(data + b"\r\n")


def check_telnet(address, password, timeout):
    with socket.create_connection((address, 23), timeout=timeout) as connection:
        console = Console(connection)
        console.await_text(b"login:", timeout)
        console.send(b"root")
        console.await_text(b"Password:", timeout)
        console.send(password)
        console.await_text(b"# ", timeout)
        console.send(b"test \"$(id -u)\" = 0 && printf '\\n%s%s\\n' SDX86_TELNET_ OK")
        console.await_text(b"\nSDX86_TELNET_OK", timeout)
    print("PASS Telnet authenticated an independent root session", flush=True)
