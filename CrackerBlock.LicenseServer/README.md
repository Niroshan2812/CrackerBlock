# CrackerBlock Stealth License Server (ASP.NET Core 9 + SQLCipher + Ed25519)

A standalone, zero-UI, backend-only licensing and PayHere webhook server designed specifically for **CrackerBlock Guardian** on **AWS EC2 (`t4g.micro` / `t3.micro`)**.

---

## Security & Architecture Highlights

* **Zero Public UI / Stealth Surface:** No web portal, no Swagger, no `Server` header, and all unknown routes drop silently (`444` in Nginx / empty `404` in Kestrel).
* **Full Database Encryption at Rest (`SQLCipher`):** Entire SQLite database (tables, indexes, WAL) is encrypted with **AES-256 + HMAC-SHA512** using `CB_SQLCIPHER_KEY`. Raw license keys are never stored in plaintext (only HMAC-SHA256 digests + short support prefix `CB-XXXX`).
* **Ed25519 Signed Leases (Pinned Public Key):** Every activation and 24-hour heartbeat response is canonically signed with the server's **Ed25519 Private Key** and echoed with the client's anti-replay `nonce`.
* **Segmented `fp_v2` Hardware Matching:** Supports 3-of-5 fuzzy segment matching so legitimate SSD/OS upgrades don't break a customer's license.
* **Localhost-Only Admin (`127.0.0.1:5051`):** Manual key issuance (for bank transfers), revocation, and revenue stats are bound strictly to EC2 loopback — accessible only via SSH / AWS SSM.
* **PayHere Checkout & Webhook (`md5sig`):** Computes PayHere checkout hashes server-side and processes `notify_url` webhooks idempotently with constant-time `md5sig` verification.

---

## Seeded Sri Lanka LKR Plans

| Plan Code | Name | Price (LKR) | Term | Max PCs |
| :--- | :--- | :---: | :---: | :---: |
| `yearly_1pc` | CrackerBlock 1-Year Focus (1 PC) | 1,990 | 365 Days | 1 |
| `lifetime_launch_1pc` | CrackerBlock Lifetime Founder Offer (1 PC) | 2,990 | Lifetime | 1 |
| `lifetime_1pc` | CrackerBlock Lifetime Guardian (1 PC) | 4,490 | Lifetime | 1 |
| `family_3pc` | CrackerBlock Family Shield Lifetime (3 PCs) | 7,990 | Lifetime | 3 |

---

## Local Development & Testing

```bash
# Run all crypto, SQLCipher encryption, and end-to-end API integration tests
dotnet test CrackerBlock.LicenseServer.sln

# Run server locally (Public :5000, Localhost Admin :5051)
dotnet run --project src/CrackerBlock.LicenseServer
```

---

## AWS EC2 Deployment (`t4g.micro` ARM64 or `t3.micro` x64)

```bash
chmod +x deploy.sh scripts/admin-cli.sh scripts/backup-to-s3.sh
./deploy.sh

# Issue a manual license key (e.g. bank transfer) via SSH loopback
./scripts/admin-cli.sh issue lifetime_1pc buyer@example.com "Sampath Bank transfer"

# Check live stats and pinned Ed25519 public key
./scripts/admin-cli.sh stats
./scripts/admin-cli.sh pubkey
```
