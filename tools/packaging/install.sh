#!/bin/sh
set -eu

# The release publisher fills these values from the validated package receipts.
tag='@RELEASE_TAG@'
fail() {
    printf 'Memoria FF8: %s\n' "$*" >&2
    exit 1
}

platform=$(uname -s)
arch=$(uname -m)
case "$platform" in
    Linux)
        [ "$arch" = x86_64 ] || fail "The Linux package requires x64 hardware (found $arch)."
        rid=linux-x64
        expected='@LINUX_X64_SHA256@'
        parent="$HOME/Games"
        name=Memoria-FF8
        launcher=Memoria.Launcher
        manifest=Data/distribution.json
        ;;
    Darwin)
        version=$(sw_vers -productVersion)
        [ "${version%%.*}" -ge 26 ] || fail "The Mac package requires macOS 26 or later (found $version)."
        # A terminal running under Rosetta reports x86_64 on Apple Silicon.
        if [ "$arch" = x86_64 ] && [ "$(sysctl -n hw.optional.arm64 2>/dev/null || :)" = 1 ]; then
            arch=arm64
        fi
        case "$arch" in
            arm64) rid=osx-arm64; expected='@OSX_ARM64_SHA256@' ;;
            x86_64) rid=osx-x64; expected='@OSX_X64_SHA256@' ;;
            *) fail "Unsupported Mac architecture: $arch." ;;
        esac
        parent="$HOME/Applications"
        name=Memoria.FF8.app
        launcher=Contents/MacOS/Memoria.Launcher
        manifest=Contents/Resources/Data/distribution.json
        ;;
    *) fail "This installer supports Linux and macOS (found $platform)." ;;
esac

destination="$parent/$name"
complete_package() {
    [ -f "$1/$launcher" ] && [ -x "$1/$launcher" ] && [ -f "$1/$manifest" ] &&
        { [ "$platform" = Linux ] || [ -f "$1/Contents/Info.plist" ]; }
}

if [ ! -e "$destination" ] && [ ! -L "$destination" ]; then
    mkdir -p "$parent"
    stage=$(mktemp -d "$parent/.memoria-install.XXXXXXXX")
    trap 'rm -rf "$stage"' EXIT
    trap 'exit 1' HUP INT TERM

    archive="Memoria-FF8-$rid.tar.gz"
    printf 'Downloading %s (%s)…\n' "$archive" "$tag"
    curl -fL --retry 2 -o "$stage/$archive" "https://github.com/Albeoris/Memoria.FF8/releases/download/$tag/$archive"
    if [ "$platform" = Linux ]; then
        checksum=$(sha256sum < "$stage/$archive")
    else
        checksum=$(shasum -a 256 < "$stage/$archive")
    fi
    [ "${checksum%% *}" = "$expected" ] || fail "The downloaded archive failed SHA-256 verification. Run the installation command again."

    if [ "$platform" = Linux ]; then
        mkdir "$stage/$name"
        tar -xzf "$stage/$archive" -C "$stage/$name"
        [ -f "$stage/$name/Data/Desktop/install-desktop.sh" ] && [ -f "$stage/$name/Data/Desktop/application.png" ] || fail "The archive is missing its desktop entry resources."
    else
        tar -xzf "$stage/$archive" -C "$stage"
        codesign --verify --deep --strict "$stage/$name" || fail "The downloaded Mac app failed signature verification."
    fi
    complete_package "$stage/$name" || fail "The archive is missing its launcher or distribution files."
    # Move into the parent so concurrent installers target the same basename.
    # A complete installation that appeared during the download wins.
    mv -n "$stage/$name" "$parent/" || complete_package "$destination" || fail "Could not install the package at $destination."
    rm -rf "$stage"
    trap - EXIT HUP INT TERM
fi

complete_package "$destination" || fail "An incomplete installation or another file already exists at $destination. Move it aside and run this command again."
printf 'Opening %s\n' "$destination"
if [ "$platform" = Darwin ]; then
    exec open "$destination"
fi
cd "$destination"
if [ -f Data/Desktop/install-desktop.sh ]; then
    if ! sh Data/Desktop/install-desktop.sh; then
        printf '%s\n' 'Could not register the desktop entry. Opening the launcher from the installed package.' >&2
    fi
fi
exec ./Memoria.Launcher "$@"
