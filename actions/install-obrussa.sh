#!/usr/bin/env bash
# Installs the Obrussa tool from NuGet into $RUNNER_TEMP and adds it to PATH for the following steps.
# Usage: install-obrussa.sh [version] [package-source]
# The version defaults to the one in Directory.Build.props of the action's checkout, so that the action and the tool match.
set -euo pipefail

version=${1:-}
package_source=${2:-}

if [ -z "$version" ]; then
  props="$(dirname "$0")/../Directory.Build.props"
  prefix=$(sed -n 's:.*<VersionPrefix>\([^<]*\)</VersionPrefix>.*:\1:p' "$props")
  suffix=$(sed -n 's:.*<VersionSuffix>\([^<]*\)</VersionSuffix>.*:\1:p' "$props")
  if [ -z "$prefix" ]; then
    echo "::error::VersionPrefix not found in $props"
    exit 2
  fi
  version=$prefix${suffix:+-$suffix}
fi

dir="$RUNNER_TEMP/obrussa/$version"
# Already installed by another Obrussa action in the same job
if ! { [ -d "$dir" ] && dotnet tool list --tool-path "$dir" | grep -qi '^sashimi343\.obrussa '; }; then
  args=(--version "$version" --tool-path "$dir")
  if [ -n "$package_source" ]; then args+=(--add-source "$package_source"); fi
  dotnet tool install Sashimi343.Obrussa "${args[@]}"
fi
echo "$dir" >> "$GITHUB_PATH"
