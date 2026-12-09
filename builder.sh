#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT_DIR"

CONFIGURATION="${CONFIGURATION:-Release}"
SOLUTION="${SOLUTION:-CashmanApi.sln}"
PROJECT="${PROJECT:-src/Cashman.Api/Cashman.Api.csproj}"
TEST_PROJECT="${TEST_PROJECT:-tests/Cashman.Api.Tests/Cashman.Api.Tests.csproj}"
ARTIFACTS_DIR="${ARTIFACTS_DIR:-artifacts}"
PUBLISH_DIR="${PUBLISH_DIR:-$ARTIFACTS_DIR/publish}"
TEST_RESULTS_DIR="${TEST_RESULTS_DIR:-$ARTIFACTS_DIR/test-results}"
IMAGE="${IMAGE:-cashman-api}"
TAG="${TAG:-$(git rev-parse --short HEAD 2>/dev/null || echo local)}"

log() {
    printf '\n==> %s\n' "$*"
}

require_dotnet() {
    if ! command -v dotnet >/dev/null 2>&1; then
        echo "dotnet SDK was not found on PATH." >&2
        exit 1
    fi
}

require_docker() {
    if ! command -v docker >/dev/null 2>&1; then
        echo "docker was not found on PATH." >&2
        exit 1
    fi
}

usage() {
    cat <<EOF
Usage: bash builder.sh <command>

Commands:
  restore   Restore NuGet packages for $SOLUTION
  build     Build $SOLUTION in $CONFIGURATION
  test      Run $TEST_PROJECT and write TRX results to $TEST_RESULTS_DIR
  publish   Publish $PROJECT to $PUBLISH_DIR
  docker    Build the API image as $IMAGE:$TAG
  all       restore, build, test and publish
  clean     Remove build outputs and $ARTIFACTS_DIR

Environment overrides:
  CONFIGURATION (default: Release)
  SOLUTION, PROJECT, TEST_PROJECT
  ARTIFACTS_DIR, PUBLISH_DIR, TEST_RESULTS_DIR
  IMAGE (default: cashman-api), TAG (default: short git SHA or "local")
EOF
}

cmd_restore() {
    require_dotnet
    log "Restoring $SOLUTION"
    dotnet restore "$SOLUTION"
}

cmd_build() {
    require_dotnet
    log "Building $SOLUTION ($CONFIGURATION)"
    dotnet build "$SOLUTION" -c "$CONFIGURATION" --no-restore
}

cmd_test() {
    require_dotnet
    mkdir -p "$TEST_RESULTS_DIR"
    log "Testing $TEST_PROJECT ($CONFIGURATION)"
    dotnet test "$TEST_PROJECT" \
        -c "$CONFIGURATION" \
        --no-restore \
        --logger "trx;LogFileName=cashman-api.trx" \
        --results-directory "$TEST_RESULTS_DIR"
}

cmd_publish() {
    require_dotnet
    log "Publishing $PROJECT to $PUBLISH_DIR"
    dotnet publish "$PROJECT" -c "$CONFIGURATION" --no-restore -o "$PUBLISH_DIR"
}

cmd_docker() {
    require_docker
    log "Building image $IMAGE:$TAG"
    docker build -f src/Cashman.Api/Dockerfile -t "$IMAGE:$TAG" .
}

cmd_all() {
    cmd_restore
    cmd_build
    cmd_test
    cmd_publish
}

cmd_clean() {
    require_dotnet
    log "Cleaning $SOLUTION"
    dotnet clean "$SOLUTION" -c "$CONFIGURATION" >/dev/null 2>&1 || true
    rm -rf "$ARTIFACTS_DIR"
}

command="${1:-help}"
shift || true

case "$command" in
    restore) cmd_restore ;;
    build) cmd_build ;;
    test) cmd_test ;;
    publish) cmd_publish ;;
    docker) cmd_docker ;;
    all) cmd_all ;;
    clean) cmd_clean ;;
    help | -h | --help) usage ;;
    *)
        echo "Unknown command: $command" >&2
        usage >&2
        exit 1
        ;;
esac
