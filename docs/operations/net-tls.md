# Net TCP TLS (Login / Zone)

Login and Zone accept **only TLS 1.2+** on the Net TCP ports. There is no plaintext fallback.

## Server

- Certificate and private key PEM paths: `FINEAGE_NET_TLS_CERT_PATH`, `FINEAGE_NET_TLS_KEY_PATH`.
- Handshake deadline: `FINEAGE_NET_TLS_HANDSHAKE_DEADLINE_MS` (required, **1..30000** ms). Each accept applies `CancelAfter` to `AuthenticateAsServerAsync`.
- Failures increment `fineage_connections_tls_handshake_failed_total` with label `endpoint` (`login` / `zone`). Per-IP accept limits live in SEC-5 ([#1334](https://github.com/FioraSolutions/Fineage-Backend/pull/1334)): **admit → TLS handshake (deadline) → `NetConnection`**.

## Client trust model (pin-only)

Fineage uses **SPKI pin-only** trust on the Net client:

- The client **does not** rely on system CA trust or hostname validation for the game socket.
- After the TLS handshake, the server leaf certificate is accepted only when  
  `base64(SHA-256(SubjectPublicKeyInfo))` is listed in `FINEAGE_NET_TLS_SPKI_PINS` (comma-separated).
- **Primary + backup** pins support rotation: ship the new public key’s pin before reissuing the leaf on the new key.
- Self-signed server certificates are normal; the pin is the security anchor (256-bit SPKI digest).

Server-side C# helper: `NetTlsSpki.ComputeSha256Pin(X509Certificate2)`.

Unity must mirror that algorithm and enforce the same pin set (pin-only, not “CA chain then pin”).

Dev PEM and primary pin: `scripts/ensure-dev-net-tls.sh` (regenerates pin when the dev certificate file changes).

## Deploy gate

`deploy/release-switch.sh` refuses a release switch unless TLS files exist, deadline is in range, cert/key are a matching pair, each pin entry is well-formed base64, and the pin derived from the configured certificate appears in `FINEAGE_NET_TLS_SPKI_PINS`.