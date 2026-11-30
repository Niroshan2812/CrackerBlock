#!/usr/bin/env bash
# Automated Let's Encrypt HTTPS setup for EC2 (supports custom domain $1 or automatic free <IP>.sslip.io)
set -euo pipefail

DOMAIN="${1:-}"
EMAIL="${2:-admin@crackerblock.com}"

if [ -z "$DOMAIN" ]; then
    PUBLIC_IP=$(curl -fsS http://checkip.amazonaws.com | tr -d '[:space:]')
    DOMAIN="${PUBLIC_IP//./-}.sslip.io"
    echo "[SSL] No custom domain provided — using free HTTPS hostname: ${DOMAIN}"
fi

echo "[1/4] Installing Certbot if needed..."
if ! command -v certbot >/dev/null 2>&1; then
    sudo apt-get update -y
    sudo apt-get install -y certbot
fi

echo "[2/4] Stopping Nginx temporarily for Let's Encrypt HTTP-01 challenge..."
docker compose stop cb-nginx >/dev/null 2>&1 || true

echo "[3/4] Requesting Let's Encrypt TLS certificate for ${DOMAIN}..."
sudo certbot certonly --standalone --non-interactive --agree-tos \
    -m "$EMAIL" -d "$DOMAIN" --keep-until-expiring

echo "[4/4] Updating nginx/nginx.conf for ${DOMAIN} and starting cb-nginx..."
sed -i "s|sync\.crackerblock\.com|${DOMAIN}|g" nginx/nginx.conf
docker compose up -d cb-nginx

echo ""
echo "========================================================"
echo "  HTTPS Stealth Gateway Active!"
echo "  ServerBaseUrl: https://${DOMAIN}"
echo "========================================================"
echo "Verify stealth drop on root (should fail/empty reply):"
curl -skI "https://${DOMAIN}/" || true
