#!/usr/bin/env bash
# The Developer ID Application certificate for the Mac app, made without a Mac. Apple's own way
# is Keychain Access on a Mac; all it does there is make a key and a certificate signing
# request, and openssl does the same on Windows (Git Bash) or anywhere else. The certificate
# then goes into the repository's secrets, and desktop-macos.yml signs and notarizes with it
# (docs/macos.md, "Signing and notarizing").
#
#   tools/developer-id.sh csr you@example.com "Your Name"   # 1. key + request
#   tools/developer-id.sh p12 ~/Downloads/developerID_application.cer   # 2. after Apple
#   tools/developer-id.sh secrets                           # 3. into GitHub, once
#
# Everything is kept in VIBLYY_SIGNING, by default a folder in your home folder and never in
# the repository: the private key there is what signs Viblyy as you. Back the folder up
# somewhere safe. Lose the key and the certificate is useless (make a new one); leak it and
# anyone can sign as you (revoke it at developer.apple.com).
set -euo pipefail

# Git Bash turns an argument that starts with "/" into a Windows path, which would make
# openssl's "/CN=…" subject a folder name. With that off, the paths handed to openssl are
# written the Windows way by hand (cygpath), since openssl on Windows reads no /c/… paths.
export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*'
native() { if command -v cygpath >/dev/null; then cygpath -m "$1"; else printf '%s\n' "$1"; fi; }

dir="$(native "${VIBLYY_SIGNING:-$HOME/viblyy-signing}")"
key="$dir/developer-id.key"
csr="$dir/developer-id.certSigningRequest"
p12="$dir/developer-id.p12"
# The intermediate that signs Developer ID certificates made since 2019 ("G2 Sub-CA" in the
# form). It goes into the .p12 so the runner can build the chain up to Apple's root, which
# macOS already trusts; without it `security find-identity -v` finds no valid identity.
ca_url="https://www.apple.com/certificateauthority/DeveloperIDG2CA.cer"
ca="${VIBLYY_DEVELOPER_ID_CA:-}"   # a local PEM or DER file instead of ca_url; for tests

die() { echo "developer-id: $*" >&2; exit 1; }
pem() { # DER or PEM in, PEM out
  if grep -q -- '-----BEGIN CERTIFICATE-----' "$1" 2>/dev/null; then cat "$1"
  else openssl x509 -inform DER -in "$1"; fi
}

gh_cli() {
  if command -v gh >/dev/null; then gh "$@"
  elif [ -x "/c/Program Files/GitHub CLI/gh.exe" ]; then "/c/Program Files/GitHub CLI/gh.exe" "$@"
  else die "GitHub CLI (gh) not found"; fi
}

case "${1:-}" in
csr)
  email="${2:?give the email address of your Apple ID}"
  name="${3:?give your name as on your Apple developer account}"
  mkdir -p "$dir"
  chmod 700 "$dir" 2>/dev/null || true
  [ -e "$key" ] && die "$key already exists. Move it away first if you mean to start over; a certificate made from it stops working without it."
  # RSA 2048 is what Apple's form asks for.
  openssl genrsa -out "$key" 2048 2>/dev/null
  chmod 600 "$key" 2>/dev/null || true
  openssl req -new -key "$key" -out "$csr" -subj "/emailAddress=$email/CN=$name/C=SE"
  cat <<EOF
Made:
  $key   (private: never commit, send or upload it)
  $csr

Next, at developer.apple.com → Certificates, IDs & Profiles → Certificates → +:
  1. Choose "Developer ID Application", then "G2 Sub-CA".
  2. Upload $csr
  3. Download the certificate (developerID_application.cer) and run
       tools/developer-id.sh p12 <the downloaded .cer>
EOF
  ;;

p12)
  cer="${2:?give the .cer file Apple let you download}"
  [ -f "$key" ] || die "no key in $dir. The certificate belongs to the key its request was made with; run this where you ran 'csr', or set VIBLYY_SIGNING."
  [ -f "$cer" ] || die "no file $cer"
  work="$(native "$(mktemp -d)")"
  trap 'rm -rf "$work"' EXIT
  pem "$cer" > "$work/cert.pem" || die "$cer is not a certificate"

  subject="$(openssl x509 -in "$work/cert.pem" -noout -subject -nameopt multiline | sed -n 's/^ *commonName *= *//p')"
  case "$subject" in
    "Developer ID Application: "*) ;;
    *) die "this is \"$subject\", not a Developer ID Application certificate. Choose that type in the form; Apple Development and Mac App Distribution certificates do not work outside the App Store." ;;
  esac

  # The certificate must be for this key: a new request made after the one Apple signed
  # leaves a certificate nothing can use.
  [ "$(openssl x509 -in "$work/cert.pem" -noout -pubkey | openssl sha256)" = \
    "$(openssl pkey -in "$key" -pubout | openssl sha256)" ] \
    || die "the certificate was made from another request than the key in $dir"

  if [ -n "$ca" ]; then pem "$ca" > "$work/ca.pem"
  else curl -fsSL "$ca_url" -o "$work/ca.der" || die "could not download $ca_url"; pem "$work/ca.der" > "$work/ca.pem"; fi
  # -ignore_critical: a real Developer ID certificate carries Apple's own extension
  # 1.2.840.113635.100.6.1.13 marked critical, which openssl does not know and so refuses.
  # The signature is still checked against the intermediate.
  openssl verify -ignore_critical -partial_chain -CAfile "$work/ca.pem" "$work/cert.pem" >/dev/null 2>&1 \
    || die "the certificate is not signed by Apple's Developer ID G2 intermediate. Was \"G2 Sub-CA\" chosen?"

  password="$(openssl rand -hex 24)"
  # 3DES and SHA-1 on purpose: OpenSSL 3 writes AES and PBKDF2 by default, which
  # `security import` on older macOS rejects as a wrong password.
  openssl pkcs12 -export -inkey "$key" -in "$work/cert.pem" -certfile "$work/ca.pem" \
    -name "$subject" -keypbe PBE-SHA1-3DES -certpbe PBE-SHA1-3DES -macalg sha1 \
    -passout "pass:$password" -out "$p12"
  chmod 600 "$p12" 2>/dev/null || true
  openssl pkcs12 -in "$p12" -passin "pass:$password" -noout 2>/dev/null \
    || openssl pkcs12 -legacy -in "$p12" -passin "pass:$password" -noout \
    || die "the .p12 just written does not open with its password"
  printf '%s' "$password" > "$dir/developer-id.p12.password"
  chmod 600 "$dir/developer-id.p12.password" 2>/dev/null || true
  expires="$(openssl x509 -in "$work/cert.pem" -noout -enddate | cut -d= -f2)"
  cat <<EOF
Made $p12 for
  $subject
valid until $expires, with its password in $dir/developer-id.p12.password.

Next: tools/developer-id.sh secrets
EOF
  ;;

secrets)
  [ -f "$p12" ] || die "no $p12: run 'p12' first"
  # The app-specific password is made at account.apple.com → Sign-In and Security →
  # App-Specific Passwords; notarytool signs in with it instead of your real password. The
  # team id is the ten characters under Membership details at developer.apple.com/account.
  # None of the three holds a space, and a pasted value often brings one along: a space
  # copied with it, or the carriage return a Windows console ends the line with. Left in,
  # the Apple ID is a wrong one and notarytool answers 401.
  bare() { printf '%s' "$1" | tr -d '[:space:]'; }
  read -r -p "Apple ID (email): " apple_id; apple_id="$(bare "$apple_id")"
  [[ "$apple_id" =~ ^[^@]+@[^@]+$ ]] || die "an Apple ID is an email address"
  read -r -p "Team ID (10 characters): " team_id; team_id="$(bare "$team_id")"
  [[ "$team_id" =~ ^[A-Z0-9]{10}$ ]] || die "a team id is ten capital letters and digits"
  read -r -s -p "App-specific password (xxxx-xxxx-xxxx-xxxx, not shown): " app_password; echo
  app_password="$(bare "$app_password")"
  [[ "$app_password" =~ ^[a-z]{4}-[a-z]{4}-[a-z]{4}-[a-z]{4}$ ]] \
    || die "an app-specific password looks like abcd-efgh-ijkl-mnop; your Apple ID password does not work here"

  # Each value goes to gh on stdin, so none of them is on a command line or in a log.
  base64 < "$p12" | tr -d '\r\n' | gh_cli secret set MACOS_CERT_P12
  gh_cli secret set MACOS_CERT_PASSWORD < "$dir/developer-id.p12.password"
  printf '%s' "$apple_id" | gh_cli secret set APPLE_ID
  printf '%s' "$team_id" | gh_cli secret set APPLE_TEAM_ID
  printf '%s' "$app_password" | gh_cli secret set APPLE_APP_PASSWORD
  cat <<EOF
Set the five secrets. Next: Actions → desktop-macos → Run workflow on main. That run signs
with the Developer ID, starts the app, and notarizes both apps and both disk images
(docs/macos.md).
EOF
  ;;

*)
  sed -n '2,16p' "$0" | sed 's/^# \{0,1\}//'
  exit 2
  ;;
esac
