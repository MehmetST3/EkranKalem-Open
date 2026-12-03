"""Pin an EK test listener before sending its bearer token."""

from contextlib import contextmanager
from hashlib import sha256
import hmac
from http.client import HTTPSConnection
import ssl


@contextmanager
def pinned_https(host: str, port: int, pin: str, timeout: float):
    # Test listeners are self-signed; the out-of-band DER fingerprint is the trust anchor.
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    tls.check_hostname = False
    tls.verify_mode = ssl.CERT_NONE
    connection = HTTPSConnection(host, port, timeout=timeout, context=tls)
    try:
        connection.connect()
        sock = connection.sock
        assert isinstance(sock, ssl.SSLSocket)
        cert = sock.getpeercert(binary_form=True)
        if cert is None or not hmac.compare_digest(sha256(cert).hexdigest(), pin):
            raise ssl.SSLCertVerificationError(
                "EkranKalem test certificate did not match its pin"
            )
        yield connection
    finally:
        connection.close()
