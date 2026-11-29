"""Load the three packaged voice libraries on their native runner and check their ABI."""

import argparse
import ctypes
import pathlib
import re
import subprocess
import sys

DEBUG_CRT = re.compile(
    r"^\s*(?:ucrtbased|(?:vcruntime|msvcp|msvcr|mfc|mfcm|vccorlib|concrt|vcomp)"
    r"\d[\w]*d(?:_\w+)?)\.dll\s*$",
    re.IGNORECASE | re.MULTILINE,
)


def load(directory, name, extension, dumpbin):
    """Load one exact staged file after rejecting Windows debug CRT imports."""
    path = directory / f"{name}.{extension}"
    if not path.is_file():
        raise SystemExit(f"Missing staged native library: {path}")
    if dumpbin:
        imports = subprocess.check_output([dumpbin, "/IMPORTS", str(path)], text=True)
        debug_import = DEBUG_CRT.search(imports)
        if debug_import:
            raise SystemExit(f"{path.name} imports the debug runtime {debug_import.group().strip()}")
        headers = subprocess.check_output([dumpbin, "/HEADERS", str(path)], text=True)
        if not re.search(r"\b8664 machine \(x64\)", headers, re.IGNORECASE):
            raise SystemExit(f"{path.name} is not a Windows x64 binary")
    try:
        return ctypes.CDLL(str(path))
    except OSError as error:
        raise SystemExit(f"Could not load {path}: {error}") from error


def check_version(name, actual, expected):
    """Confirm the runtime library identifies the requested release."""
    if actual != expected:
        raise SystemExit(f"{name} reported {actual!r}, expected {expected!r}")
    print(f"{name}: {actual}")


def main():
    """Exercise the entry points used during voice startup."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=pathlib.Path)
    parser.add_argument("--sodium-version", required=True)
    parser.add_argument("--opus-version", required=True)
    parser.add_argument("--dumpbin", type=pathlib.Path)
    args = parser.parse_args()

    if sys.platform == "win32" and not args.dumpbin:
        parser.error("Windows verification requires --dumpbin to inspect dependencies")
    extension = {"win32": "dll", "linux": "so", "darwin": "dylib"}[sys.platform]
    directory = args.directory.resolve()
    sodium = load(directory, "libsodium", extension, args.dumpbin)
    sodium.sodium_init.restype = ctypes.c_int
    if sodium.sodium_init() < 0:
        raise SystemExit("libsodium failed to initialize")
    sodium.sodium_version_string.restype = ctypes.c_char_p
    check_version("libsodium", sodium.sodium_version_string().decode(), args.sodium_version)
    # Both transport modes and the legacy secretbox binding use this library.
    for name in (
        "crypto_aead_xchacha20poly1305_ietf_encrypt_detached",
        "crypto_aead_xchacha20poly1305_ietf_decrypt_detached",
        "crypto_secretbox_easy",
        "crypto_secretbox_open_easy",
    ):
        getattr(sodium, name)

    opus = load(directory, "libopus", extension, args.dumpbin)
    opus.opus_get_version_string.restype = ctypes.c_char_p
    check_version("libopus", opus.opus_get_version_string().decode().removeprefix("libopus "), args.opus_version)
    for name in ("opus_encoder_create", "opus_decoder_create", "opus_encode", "opus_decode"):
        getattr(opus, name)

    dave = load(directory, "libdave", extension, args.dumpbin)
    # DAVE protocol version 1 also existed before the 1.3.0 C ABI change.
    for name in ("daveSessionAddRecognizedUser", "daveSessionRemoveRecognizedUser",
                 "daveSessionProcessProposals", "daveSessionProcessWelcome"):
        getattr(dave, name)
    dave.daveMaxSupportedProtocolVersion.restype = ctypes.c_uint16
    version = dave.daveMaxSupportedProtocolVersion()
    if version < 1:
        raise SystemExit(f"libdave reported unsupported protocol version {version}")
    print(f"libdave: 1.3 ABI exports present, max DAVE protocol {version}")


if __name__ == "__main__":
    main()
