#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

DESTINATION="${1:-${REPO_ROOT}/ErsatzTV/bin/Debug/net10.0}"
TAG_FILE="${REPO_ROOT}/.github/next-tag"

if [[ ! -f "${TAG_FILE}" ]]; then
    echo "Error: Tag file not found at ${TAG_FILE}" >&2
    exit 1
fi

TAG="$(tr -d '[:space:]' < "${TAG_FILE}")"
OS="$(uname -s)"
ARCH="$(uname -m)"

case "${OS}" in
    Linux)
        case "${ARCH}" in
            x86_64)
                PLATFORM="linux-x64"
                ;;
            aarch64|arm64)
                PLATFORM="linux-arm64"
                ;;
            *)
                echo "Unsupported Linux architecture: ${ARCH}" >&2
                exit 1
                ;;
        esac
        ;;
    Darwin)
        case "${ARCH}" in
            x86_64)
                PLATFORM="macos-x64"
                ;;
            arm64)
                PLATFORM="macos-arm64"
                ;;
            *)
                echo "Unsupported macOS architecture: ${ARCH}" >&2
                exit 1
                ;;
        esac
        ;;
    *)
        echo "Unsupported OS: ${OS}" >&2
        exit 1
        ;;
esac

ARCHIVE_NAME="ersatztv-next-${TAG}-${PLATFORM}.tar.gz"
URL="https://github.com/ErsatzTV/next-develop-builds/releases/download/${TAG}/${ARCHIVE_NAME}"

echo "Downloading Next binary (${TAG} for ${PLATFORM})..."
echo "Source: ${URL}"
echo "Destination: ${DESTINATION}"

mkdir -p "${DESTINATION}"
TEMP_DIR="$(mktemp -d)"
trap 'rm -rf "${TEMP_DIR}"' EXIT

ARCHIVE_PATH="${TEMP_DIR}/${ARCHIVE_NAME}"

if command -v curl >/dev/null 2>&1; then
    curl -fsSL -o "${ARCHIVE_PATH}" "${URL}"
elif command -v wget >/dev/null 2>&1; then
    wget -qO "${ARCHIVE_PATH}" "${URL}"
else
    echo "Error: Neither curl nor wget found in PATH." >&2
    exit 1
fi

echo "Extracting ersatztv-channel..."
tar -xzf "${ARCHIVE_PATH}" -C "${DESTINATION}" --strip-components=1 "ersatztv-next-${TAG}-${PLATFORM}/ersatztv-channel"
chmod +x "${DESTINATION}/ersatztv-channel"

echo "Successfully installed ersatztv-channel to ${DESTINATION}/ersatztv-channel"
echo "Verified version:"
"${DESTINATION}/ersatztv-channel" --version
