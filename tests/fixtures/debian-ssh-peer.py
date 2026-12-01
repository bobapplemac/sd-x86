"""Single-command SSH peer for a private TAP namespace."""
import argparse
import hmac
import socket
import threading

import paramiko

parser = argparse.ArgumentParser()
parser.add_argument("host_key")
parser.add_argument("guest_public_key")
parser.add_argument("--address", default="192.0.2.1")
args = parser.parse_args()
host_key = paramiko.Ed25519Key.from_private_key_file(args.host_key)
with open(args.guest_public_key, "rb") as source:
    expected_key = source.read().split()[1]

class Session(paramiko.ServerInterface):
    def __init__(self):
        self.exec_requested = threading.Event()

    def get_allowed_auths(self, username):
        return "publickey"

    def check_auth_publickey(self, username, key):
        if username == "sdx86-lab" and hmac.compare_digest(key.get_base64().encode(), expected_key):
            return paramiko.AUTH_SUCCESSFUL
        return paramiko.AUTH_FAILED

    def check_channel_request(self, kind, channel_id):
        if kind == "session":
            return paramiko.OPEN_SUCCEEDED
        return paramiko.OPEN_FAILED_ADMINISTRATIVELY_PROHIBITED

    def check_channel_exec_request(self, channel, command):
        if command == b"sdx86-peer-check":
            self.exec_requested.set()
            return True
        return False

with socket.socket() as listener:
    listener.bind((args.address, 2222))
    listener.listen(1)
    print("Ready isolated SSH peer", flush=True)
    connection, address = listener.accept()
    with paramiko.Transport(connection) as transport:
        transport.add_server_key(host_key)
        session = Session()
        transport.start_server(server=session)
        channel = transport.accept(300)
        if channel is None or not session.exec_requested.wait(300):
            raise RuntimeError("Expected the isolated SSH session and check command")
        channel.sendall(b"SDX86_INDEPENDENT_PEER\n")
        channel.send_exit_status(0)
        channel.shutdown_write()
        channel.close()
    print("PASS independent SSH server authenticated " + address[0], flush=True)
