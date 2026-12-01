#!/usr/bin/env bash
set -euo pipefail

tool_root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
source_root=$(cd "${2:-$tool_root}" && pwd)
version=${1:-$(tr -d '\r\n' < "$source_root/VERSION")}
output_dir=${3:-"$source_root/artifacts/release"}
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Expected version MAJOR.MINOR.PATCH, got '$version'." >&2; exit 1; }
command -v patchelf >/dev/null || { echo "patchelf is required to package Linux native libraries." >&2; exit 1; }

commit=$(git -C "$source_root" rev-parse --short HEAD)
project="$source_root/src/Lantern.Web/Lantern.Web.csproj"
meili_version=1.57.0
meili_deb_sha256=c04c86984a1993451aab9c74d9549bca09aa9149b0e9db6fef973e073a002211
mkdir -p "$output_dir"
work_dir=$(mktemp -d)
trap 'rm -rf -- "$work_dir"' EXIT
stage="$work_dir/package"
mkdir -p "$stage"/{app,bin/meilisearch,config,docs}

(
    cd "$source_root"
    dotnet restore "$project" --runtime linux-x64
    dotnet publish "$project" --configuration Release --runtime linux-x64 --self-contained true --no-restore \
        --output "$stage/app" "-p:Version=$version" "-p:InformationalVersion=$version+$commit"
)
find "$stage/app" -type f \( -iname 'appsettings*.local.json' -o -iname 'appsettings.development.json' -o -name '.env*' \) -delete

# LlamaPure 1.0.7 publishes unversioned filenames, while ELF dependencies use
# SONAMEs. Give every library its own origin-relative search path so indirect
# dependencies also resolve when Lantern starts directly or through systemd.
for library in "$stage"/app/{libggml-base,libggml-cpu,libggml,libllama}.so; do
    patchelf --set-rpath '$ORIGIN' "$library"
    soname=$(patchelf --print-soname "$library")
    if [[ "$soname" != "${library##*/}" ]]; then
        [[ "$soname" =~ ^lib[a-z-]+\.so\.[0-9]+$ ]] || { echo "Unexpected native SONAME: $soname" >&2; exit 1; }
        cp "$library" "$stage/app/$soname"
    fi
done

meili_deb=${MEILISEARCH_DEB:-"$work_dir/meilisearch.deb"}
if [[ -z ${MEILISEARCH_DEB:-} ]]; then
    curl --fail --silent --show-error --location --retry 3 --max-time 180 \
        "https://github.com/meilisearch/meilisearch/releases/download/v$meili_version/meilisearch.deb" -o "$meili_deb"
fi
actual_hash=$(sha256sum < "$meili_deb")
if [[ ${actual_hash%% *} != "$meili_deb_sha256" ]]; then
    echo "Meilisearch $meili_version Debian archive failed SHA-256 validation: $meili_deb" >&2
    exit 1
fi
dpkg-deb -x "$meili_deb" "$work_dir/meili"
install -m 755 "$work_dir/meili/usr/bin/meilisearch" "$stage/bin/meilisearch/meilisearch"
cp "$tool_root/licenses/meilisearch-MIT.txt" "$stage/bin/meilisearch/LICENSE"
install -m 755 "$tool_root/start-lantern.sh" "$stage/start-lantern.sh"
jq '
    .Meilisearch.ApiKeyFile = "" |
    .SecretStore.Directory = "/etc/lantern/secrets" |
    .MeilisearchProcess.ExecutablePath = "../bin/meilisearch/meilisearch" |
    .MeilisearchProcess.DataDirectory = "/var/lib/lantern/meilisearch" |
    .MeilisearchProcess.MasterKeyFile = "/etc/lantern/secrets/meili-master-key.txt" |
    .Embedding.ModelPath = "../models/granite-embedding-97M-multilingual-r2.gguf"
' "$source_root/config/appsettings.example.json" > "$stage/config/appsettings.example.json"
cp "$source_root/LICENSE" "$stage/"
for doc in INSTALL.md administration.md operations.md backup-recovery.md security.md dependencies.md deployment.ja.md; do
    cp "$source_root/docs/$doc" "$stage/docs/"
done
printf '%s\n' "$version" > "$stage/VERSION"

meili_hash=$(sha256sum < "$stage/bin/meilisearch/meilisearch")
llama_version=$(sed -n 's/.*Include="LlamaPure" Version="\([^"]*\)".*/\1/p' "$source_root/src/Lantern.Embedding/Lantern.Embedding.csproj")
jq -n --arg version "$version" --arg commit "$commit" --arg timestamp "$(date -u +%FT%TZ)" \
    --arg meili_version "$meili_version" --arg meili_hash "${meili_hash%% *}" --arg llama_version "$llama_version" \
    '{product:"Lantern",version:$version,commit:$commit,buildTime:$timestamp,runtime:"linux-x64",
      deployment:"self-contained",components:{dotnet:"10",meilisearch:$meili_version,llamapure:$llama_version,
      embeddingModel:"granite-embedding-97M-multilingual-r2.gguf"},
      checksums:{meilisearch:$meili_hash,embeddingModel:"not-included"}}' > "$stage/manifest.json"

archive="Lantern-$version-linux-x64.tar.gz"
tar -czf "$work_dir/$archive" -C "$stage" .
(cd "$work_dir" && sha256sum "$archive" > "$archive.sha256")
mv -f -- "$work_dir/$archive" "$work_dir/$archive.sha256" "$output_dir/"
printf 'Archive: %s/%s\nChecksum: %s/%s.sha256\n' "$output_dir" "$archive" "$output_dir" "$archive"
