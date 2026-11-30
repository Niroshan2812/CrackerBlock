#!/usr/bin/env bash
set -euo pipefail

echo "========================================================"
echo "  CrackerBlock Stealth License Server — EC2 Deployer    "
echo "========================================================"

mkdir -p data certbot-www
# Ensure non-root container user (appuser uid 1001) owns the encrypted SQLCipher data directory
sudo chown -R 1001:1001 data || chown -R 1001:1001 data || true

if [ ! -f .env ]; then
    echo "[1/3] Bootstrapping fresh cryptographically random secrets in .env..."
    SQLCIPHER_KEY=$(openssl rand -hex 32)
    HMAC_SECRET=$(openssl rand -hex 32)
    KEY_PEPPER=$(openssl rand -hex 24)
    WEBHOOK_SLUG=$(openssl rand -hex 16)
    # Generate 32-byte raw Ed25519 private key seed (base64)
    ED25519_PRIV=$(openssl rand -base64 32)

    cat > .env <<EOF
CB_PRODUCTION_MODE=true
CB_DB_PATH=/app/data/cb_licenses.db
CB_SQLCIPHER_KEY=${SQLCIPHER_KEY}
CB_ED25519_PRIVATE_KEY_B64=${ED25519_PRIV}
CB_REQUEST_HMAC_SECRET=${HMAC_SECRET}
CB_KEY_HASH_PEPPER=${KEY_PEPPER}
PAYHERE_SANDBOX=true
PAYHERE_MERCHANT_ID=CHANGE_ME
PAYHERE_MERCHANT_SECRET=CHANGE_ME
PAYHERE_WEBHOOK_SLUG=${WEBHOOK_SLUG}
CB_ALLOWED_WEBSITE_ORIGIN=https://crackerblock.com
CB_OFFLINE_LEASE_DAYS=14
CB_MAX_DEVICE_TRANSFERS=2
CB_PUBLIC_PORT=5000
CB_ADMIN_PORT=5051
SMTP_HOST=
SMTP_PORT=587
SMTP_USERNAME=
SMTP_PASSWORD=
SMTP_FROM_EMAIL=licenses@crackerblock.com
SMTP_FROM_NAME=CrackerBlock Guardian
EOF
    chmod 600 .env
    echo "Created .env (chmod 600). Update PAYHERE_MERCHANT_ID, PAYHERE_MERCHANT_SECRET, and SMTP_* before going live!"
fi

echo "[2/3] Building and starting cb-license-server..."
docker compose up -d --build cb-license-server

sleep 3
echo "[3/3] Verifying localhost-only admin port (127.0.0.1:5051)..."
curl -fsS http://127.0.0.1:5051/admin/stats && echo ""
echo ""
echo "Pinned Ed25519 Public Key (embed in CrackerBlock Desktop):"
curl -fsS http://127.0.0.1:5051/admin/public-key && echo ""
