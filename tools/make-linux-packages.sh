#!/usr/bin/env bash
# The .deb and .rpm of the Linux agent (#1935) from a published, smoke-tested out/ folder, with nfpm (packaging/linux/nfpm.yaml).
#   tools/make-linux-packages.sh <out folder> <version> <linux-x64|linux-arm64> <dist folder>
# nfpm is pinned to one release and checked against the SHA-256 it published before it runs. To move to a newer
# release, change NFPM_VERSION and take both hashes from that release's checksums.txt.
set -euo pipefail
out=$1 version=$2 rid=$3 dist=$4
NFPM_VERSION=2.49.2
case "$rid" in
  linux-x64) arch=amd64 rpm_arch=x86_64 ;;
  linux-arm64) arch=arm64 rpm_arch=aarch64 ;;
  *) echo "::error::no Linux packages for $rid"; exit 1 ;;
esac
# nfpm itself runs on the runner's architecture, which packages either one
case "$(uname -m)" in
  x86_64) tool=Linux_x86_64 sha=494554fc9105c0bcea5c5e8e6cb9b4ac155ff5b22f27501c9e9e8d8803ca1c15 ;;
  aarch64) tool=Linux_arm64 sha=c8fbda66464c76d0dff238ac6edbca5d818c14b333a10611f7dd9a492b7cefde ;;
  *) echo "::error::no pinned nfpm for $(uname -m)"; exit 1 ;;
esac
[ -x "$out/PhoneBoxAgent" ] || { echo "::error::$out/PhoneBoxAgent is missing or cannot be run"; exit 1; }
[ ! -e "$out/packaged" ] || { echo "::error::$out already has a package marker: it would be in the zip too"; exit 1; }

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
archive="nfpm_${NFPM_VERSION}_${tool}.tar.gz"
curl -fsSL --retry 3 -o "$work/$archive" "https://github.com/goreleaser/nfpm/releases/download/v${NFPM_VERSION}/$archive"
echo "$sha  $work/$archive" | sha256sum -c --quiet - || { echo "::error::$archive does not match its pinned SHA-256"; exit 1; }
tar -C "$work" -xzf "$work/$archive" nfpm

# the marker's first line names the manager (PackageMarker.cs); one per format, so Settings can tell them apart
mkdir "$work/markers"
printf 'deb\n' > "$work/markers/deb"
printf 'rpm\n' > "$work/markers/rpm"

# nfpm expands variables in some fields only, not in the contents' paths, so the config is filled in here
mkdir -p "$dist"
outdir=$(cd "$out" && pwd)
sed -e "s|@VERSION@|$version|g" -e "s|@ARCH@|$arch|g" -e "s|@OUT@|$outdir|g" -e "s|@MARKERS@|$work/markers|g" \
  packaging/linux/nfpm.yaml > "$work/nfpm.yaml"
if grep -n '@[A-Z]*@' "$work/nfpm.yaml"; then echo "::error::packaging/linux/nfpm.yaml has a placeholder this script does not fill"; exit 1; fi
"$work/nfpm" package --config "$work/nfpm.yaml" --packager deb --target "$dist/PhoneBox-$version-$rid.deb"
"$work/nfpm" package --config "$work/nfpm.yaml" --packager rpm --target "$dist/PhoneBox-$version-linux-$rpm_arch.rpm"
