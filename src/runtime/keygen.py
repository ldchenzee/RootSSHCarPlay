# -*- coding: utf-8 -*-
import os
import sys
from cryptography.hazmat.primitives import serialization
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey

def main():
    base = os.path.dirname(os.path.abspath(__file__))
    out = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.path.join(base, "ssh")
    force = "--force" in sys.argv[2:]
    os.makedirs(out, exist_ok=True)
    for name in ("id_car", "id_rev", "host_rev_key"):
        priv = os.path.join(out, name)
        pub = priv + ".pub"
        if not force and os.path.isfile(priv) and os.path.isfile(pub):
            continue
        key = Ed25519PrivateKey.generate()
        priv_bytes = key.private_bytes(
            serialization.Encoding.PEM,
            serialization.PrivateFormat.OpenSSH,
            serialization.NoEncryption(),
        )
        pub_bytes = key.public_key().public_bytes(
            serialization.Encoding.OpenSSH,
            serialization.PublicFormat.OpenSSH,
        ) + b" rootsshcarplay\n"
        tmp = priv + ".tmp"
        with open(tmp, "wb") as f:
            f.write(priv_bytes)
        os.replace(tmp, priv)
        tmp = pub + ".tmp"
        with open(tmp, "wb") as f:
            f.write(pub_bytes)
        os.replace(tmp, pub)
    for legacy in ("id_legacy", "id_legacy.pub"):
        p = os.path.join(out, legacy)
        if os.path.exists(p):
            os.remove(p)
    print("keygen ok:", out)

if __name__ == "__main__":
    main()
