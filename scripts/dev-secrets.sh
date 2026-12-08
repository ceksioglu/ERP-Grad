#!/usr/bin/env bash
# Stores this machine's development secrets for the API in dotnet user-secrets, outside the repository:
#   Jwt:SigningKey              a new random key that signs access tokens
#   DevelopmentUsers:Password   the password of the development users admin, sales, production, purchasing and hr
#
#   scripts/dev-secrets.sh [password]      asks for the password when none is given
#
# Run it once after cloning. Running it again changes the password and the key; restart the API afterwards
# (it gives the development users the new password, and tokens signed with the old key stop working).
set -euo pipefail
cd "$(dirname "$0")/.."

password="${1:-}"
if [ -z "$password" ]; then
    read -r -s -p "Password for the development users: " password
    echo
fi
if ! [[ ${#password} -ge 8 && "$password" =~ [[:upper:]] && "$password" =~ [[:lower:]] && "$password" =~ [[:digit:]] ]]; then
    echo "The password needs at least 8 characters, with an upper-case letter, a lower-case letter and a digit." >&2
    exit 2
fi

key="$(head -c 48 /dev/urandom | base64 | tr -d '\n')" # 384 random bits; works in Git Bash too
dotnet user-secrets --project src/Erp.Api set "Jwt:SigningKey" "$key" > /dev/null
dotnet user-secrets --project src/Erp.Api set "DevelopmentUsers:Password" "$password" > /dev/null
echo "Saved. Start (or restart) the API, then sign in as admin, sales, production, purchasing or hr with this password."
