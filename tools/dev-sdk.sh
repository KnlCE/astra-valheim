#!/bin/bash
# Build against a foundation that is not released yet: the SDK and the foundation from an
# astra-bepinex checkout beside this repository (../astra-bepinex, or ASTRA_BEPINEX), for a version
# named <base>-mono-dev in <AstraVersion> (AstraValheim.csproj). Never for a release: tools/fetch.sh
# refuses a -dev version, and the release workflow runs fetch.sh.
#
#   nuget-local/   Astra.Unity.Sdk.<base>-mono-dev.nupkg (the Mono half only)
#   foundation/    the unpacked foundation zip of the last fetch, with that build's Astra.Unity.dll and
#                  Astra.Bridge.Core.dll in BepInEx/plugins/Astra/, so tools/make-astra-gi.sh bundles it
#
# The foundation is built at version <base>: the plugin's [BepInDependency] then asks for it, so test
# with this foundation in the game's profile, never the released one.
#
# Usage: bash tools/dev-sdk.sh        (ASTRA_DEV_BUILD_DIR: where the foundation builds; default obj/dev-sdk)
# then:  dotnet restore --force-evaluate && dotnet build -c Release
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION=$(sed -n 's:.*<AstraVersion>\(.*\)</AstraVersion>.*:\1:p' AstraValheim.csproj | head -1)
case "$VERSION" in
  *-mono-dev) BASE=${VERSION%-mono-dev} ;;
  *) echo "dev-sdk.sh: <AstraVersion> is '$VERSION', a release: use tools/fetch.sh" >&2; exit 1 ;;
esac
SRC=${ASTRA_BEPINEX:-../astra-bepinex}
[ -f "$SRC/src/Astra.Unity.Sdk/Astra.Unity.Sdk.csproj" ] || { echo "dev-sdk.sh: no astra-bepinex at '$SRC' (set ASTRA_BEPINEX)" >&2; exit 1; }
[ -f foundation/unpacked/BepInEx/plugins/Astra/Astra.Unity.dll ] || { echo "dev-sdk.sh: run tools/fetch.sh once with a released <AstraVersion> first: the foundation's zip is the base" >&2; exit 1; }
OUT=${ASTRA_DEV_BUILD_DIR:-$PWD/obj/dev-sdk}
mkdir -p "$OUT" nuget-local

echo "dev-sdk.sh: building the foundation $BASE from $SRC ($(git -C "$SRC" rev-parse --short HEAD 2>/dev/null || echo '?'))"
dotnet build "$SRC/src/Astra.BepInEx5" -c Release -nologo -v q \
  -p:Version="$BASE" -p:UseArtifactsOutput=true -p:ArtifactsPath="$OUT"
MONO="$OUT/bin/Astra.BepInEx5/release"
dotnet pack "$SRC/src/Astra.Unity.Sdk" -c Release -nologo -v q \
  -p:Version="$BASE" -p:AstraSdkIl2Cpp=false -p:UseArtifactsOutput=true -p:ArtifactsPath="$OUT" \
  -p:MonoOut="$MONO/" -p:PackageOutputPath="$PWD/nuget-local"
cp "$MONO/Astra.Unity.dll" "$MONO/Astra.Bridge.Core.dll" foundation/unpacked/BepInEx/plugins/Astra/
# NuGet caches a package by id and version: a rebuilt dev package must not be served from the cache.
rm -rf "${NUGET_PACKAGES:-$HOME/.nuget/packages}/astra.unity.sdk/$VERSION"
echo "dev-sdk.sh: nuget-local/Astra.Unity.Sdk.$VERSION.nupkg and the foundation $BASE in foundation/unpacked"
