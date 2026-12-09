#!/usr/bin/env bash
# Installe pnpm à la version de package.json (packageManager), depuis l'archive de sa version sur GitHub, empreinte vérifiée
# (#113) : ni pnpm d'amorce, ni self-update, ni cache. Le pnpm d'amorce de pnpm/action-setup renommait son propre exe pendant
# son self-update, et ce renommage échouait par intermittence en EBUSY sur les runners Windows.
#   $1 : le package.json qui porte packageManager ;
#   $2 : l'archive de la plateforme du runner, pnpm-win32-x64.zip ou pnpm-linux-x64.tar.gz ;
#   EMPREINTE : le SHA-256 de cette archive, épinglé dans le workflow. Il change avec la version.
set -euo pipefail

manifeste="$1"
archive="$2"
if [ -z "${EMPREINTE:-}" ]; then
  echo "Refus : l'empreinte de l'archive (EMPREINTE) manque."
  exit 1
fi

# La forme exacte que pnpm écrit : "packageManager": "pnpm@X.Y.Z", sans plage ni empreinte.
version="$(sed -n 's/^[[:space:]]*"packageManager":[[:space:]]*"pnpm@\([0-9][0-9]*\.[0-9][0-9]*\.[0-9][0-9]*\)",\{0,1\}[[:space:]]*$/\1/p' "$manifeste")"
if [ "$(printf '%s\n' "$version" | grep -c .)" != 1 ]; then
  echo "Refus : $manifeste ne porte pas un seul packageManager de la forme pnpm@X.Y.Z."
  exit 1
fi

if [ "$RUNNER_OS" = Windows ]; then
  temp="$(cygpath -u "$RUNNER_TEMP")"
else
  temp="$RUNNER_TEMP"
fi
dossier="$temp/pnpm-$version"
rm -rf "$dossier"
mkdir -p "$dossier"

curl --fail --silent --show-error --location --retry 3 --output "$temp/$archive" \
  "https://github.com/pnpm/pnpm/releases/download/v$version/$archive"
echo "$EMPREINTE  $temp/$archive" | sha256sum --check --strict

# Le zip des runners Windows s'extrait avec le tar de Windows (bsdtar, sous System32), qui lit le zip : les images
# Windows n'ont plus unzip dans Git Bash, et le tar de Git Bash ne lit pas le zip (#163).
case "$archive" in
  *.zip) "$(cygpath -S)/tar.exe" -xf "$(cygpath -w "$temp/$archive")" -C "$(cygpath -w "$dossier")" ;;
  *.tar.gz) tar -xzf "$temp/$archive" -C "$dossier" ;;
  *)
    echo "Refus : archive inattendue, $archive."
    exit 1
    ;;
esac
rm -f "$temp/$archive"

installee="$("$dossier/pnpm" --version)"
if [ "$installee" != "$version" ]; then
  echo "Refus : pnpm installé en $installee, package.json demande $version."
  exit 1
fi

if [ "$RUNNER_OS" = Windows ]; then
  cygpath -w "$dossier" >> "$GITHUB_PATH"
else
  echo "$dossier" >> "$GITHUB_PATH"
fi
echo "pnpm $installee installé, archive $archive vérifiée."
