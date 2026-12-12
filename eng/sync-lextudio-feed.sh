#!/usr/bin/env bash
# Downloads the lextudio packages this repository pins from GitHub Packages into eng/lextudio-feed, the local
# source NuGet.config names. Restore then needs no credential, and no package source mapping (which would hide
# the RestoreAdditionalProjectSources the packaging scripts add). Run it before the first restore and after a pin
# moves; a package already present at its pinned version is kept.
#
# Credential, never put on a command line or in NuGet.config: LEXTUDIO_PACKAGES_TOKEN, else GITHUB_TOKEN, else the
# GitHub CLI's (gh auth refresh -h github.com -s read:packages).
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
feed="${root}/eng/lextudio-feed"

# id and the file whose PackageVersion (or PackageReference) pins its version.
packages=(
  "LeXtudio.UI.Text.Core|Directory.Packages.props"
)

pinned_version() { # id project
  sed -n "s/.*Package[A-Za-z]* Include=\"$1\" Version=\"\([^\"]*\)\".*/\1/p" "${root}/$2" | head -n 1
}

nuspec_version() { # nupkg; Git Bash on Windows may lack unzip, so Python reads the archive there.
  if command -v unzip >/dev/null 2>&1; then
    unzip -p "$1" '*.nuspec' 2>/dev/null
  else
    # Windows has a python3 that only opens the Store and prints nothing: use the first interpreter that reads it.
    local python nuspec
    for python in python3 python py; do
      command -v "${python}" >/dev/null 2>&1 || continue
      nuspec="$("${python}" -c 'import sys, zipfile
z = zipfile.ZipFile(sys.argv[1])
print(z.read(next(n for n in z.namelist() if "/" not in n and n.endswith(".nuspec"))).decode("utf-8", "replace"))' "$1" 2>/dev/null || true)"
      if [[ -n "${nuspec}" ]]; then
        printf '%s\n' "${nuspec}"
        break
      fi
    done
  fi | tr -d '\r' | sed -n 's:.*<version>\([^<]*\)</version>.*:\1:p' | head -n 1
}

missing=()
for entry in "${packages[@]}"; do
  id="${entry%%|*}"
  version="$(pinned_version "${id}" "${entry#*|}")"
  [[ -n "${version}" ]] || { echo "error: no pinned version of ${id} in ${entry#*|}" >&2; exit 1; }
  file="${feed}/${id}.${version}.nupkg"
  if [[ -f "${file}" && "$(nuspec_version "${file}")" == "${version}" ]]; then
    echo "Already present: ${id} ${version}"
  else
    missing+=("${id}|${version}")
  fi
done
[[ ${#missing[@]} -gt 0 ]] || exit 0

token="${LEXTUDIO_PACKAGES_TOKEN:-${GITHUB_TOKEN:-}}"
if [[ -z "${token}" ]] && command -v gh >/dev/null 2>&1; then
  token="$(gh auth token --hostname github.com 2>/dev/null || true)"
fi
[[ -n "${token}" ]] || {
  echo "error: no credential to read lextudio GitHub Packages. Run gh auth refresh -h github.com -s read:packages, or set LEXTUDIO_PACKAGES_TOKEN (or GITHUB_TOKEN) to a token with read:packages." >&2
  exit 1
}

mkdir -p "${feed}"
for entry in "${missing[@]}"; do
  id="${entry%%|*}"
  version="${entry#*|}"
  lower="$(printf '%s' "${id}" | tr '[:upper:]' '[:lower:]')"
  file="${feed}/${id}.${version}.nupkg"
  echo "Downloading ${id} ${version}"
  # The token goes to curl on stdin, never on its command line.
  if ! printf 'user = "x-access-token:%s"\n' "${token}" | curl --fail --silent --show-error --location --config - \
      --output "${file}.partial" \
      "https://nuget.pkg.github.com/lextudio/download/${lower}/${version}/${lower}.${version}.nupkg"; then
    rm -f "${file}.partial"
    echo "error: could not download ${id} ${version} from lextudio GitHub Packages (published? token with read:packages?)" >&2
    exit 1
  fi
  [[ "$(nuspec_version "${file}.partial")" == "${version}" ]] || { rm -f "${file}.partial"; echo "error: ${id} ${version}: the download is not that package" >&2; exit 1; }
  mv "${file}.partial" "${file}"
done
