#!/bin/sh
set -eu

packaging=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
temporary=$(mktemp -d)
temporary=$(CDPATH= cd -- "$temporary" && pwd -P)
trap 'rm -rf -- "$temporary"' EXIT
trap 'exit 1' HUP INT TERM
fixtures=$temporary/fixtures
mkdir -p "$fixtures" "$temporary/bin"
repo=https://github.com/Albeoris/Memoria.FF8
bridge=v0.10.3
modern=v1.0.0
bridge_id=$(printf '%040d' 1)
modern_id=$(printf '%040d' 2)
nightly_id=$(printf '%040d' 3)
export fixtures repo bridge modern bridge_id modern_id

fail() {
    printf 'Unix installer test failed: %s\n' "$*" >&2
    exit 1
}

digest() {
    if command -v sha256sum >/dev/null 2>&1; then
        sha256sum < "$1" | cut -d ' ' -f 1
    else
        shasum -a 256 < "$1" | cut -d ' ' -f 1
    fi
}

create_zip() (
    cd "$1"
    if command -v zip >/dev/null 2>&1; then
        zip -qry "$2" ./*
    else
        # The Windows Git shell can exercise these fixtures without Info-ZIP zip.
        python -c '
from pathlib import Path
from stat import S_IFREG
from sys import argv
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

with ZipFile(argv[1], "w") as archive:
    for path in sorted(Path(".").rglob("*")):
        if path.is_file():
            content = path.read_bytes()
            info = ZipInfo(path.as_posix())
            info.create_system = 3
            mode = 0o755 if path.name in ("Memoria.Launcher", "Install Helper") and content.startswith(b"#!") else 0o644
            info.external_attr = (S_IFREG | mode) << 16
            archive.writestr(info, content, compress_type=ZIP_DEFLATED)
' "$2"
    fi
)

create_archive() (
    cd "$1"
    case "$2" in
        *.tar.gz) tar -czf "$2" * ;;
        *.zip) create_zip "$1" "$2" ;;
    esac
)

# A downloaded updater verifies the handoff contract and records execution
# before simulating a fresh install or replacing only the owned launcher files.
for release in "$bridge" "$modern" nightly; do
    mkdir "$fixtures/$release"
    case "$release" in
        "$bridge") build_id=$bridge_id ;;
        "$modern") build_id=$modern_id ;;
        nightly) build_id=$nightly_id ;;
    esac
    manifest="$fixtures/$release/release-artifacts.json"
    printf '{\n  "releasePage":"%s/releases/tag/%s",\n  "schemaVersion":2,\n  "source":"%s",\n  "tag":"%s",\n  "minBootstrapProtocol":2,\n  "artifacts":[\n' "$repo" "$release" "$build_id" "$release" > "$manifest"
    separator=''
    for rid in linux-x64 osx-x64 osx-arm64; do
        if [ "$release" = nightly ] && [ "$rid" != linux-x64 ]; then
            continue
        fi
        root=$temporary/$release/$rid
        case "$rid" in
            linux-*)
                linux_package=$root
                updater=Memoria.Launcher
                if [ "$release" != "$bridge" ]; then
                    linux_package="$root/Wrapped payload"
                    updater='Wrapped payload/Bootstrap Tools/Install Helper'
                    mkdir -p "$linux_package/Bootstrap Tools"
                fi
                native=$linux_package/Memoria.Launcher
                data=$linux_package/Data
                mkdir -p "$data/Desktop"
                cp "$packaging/install-desktop.sh" "$data/Desktop/install-desktop.sh"
                chmod 644 "$data/Desktop/install-desktop.sh"
                touch "$data/Desktop/application.png"
                ;;
            osx-*)
                bundle=Memoria.FF8.app
                updater=$bundle/Contents/MacOS/Memoria.Launcher
                if [ "$release" != "$bridge" ]; then
                    bundle='Wrapped payload/Verified App.app'
                    updater="$bundle/Contents/Updater Tools/Install Helper"
                    mkdir -p "$root/$bundle/Contents/Updater Tools"
                fi
                contents=$root/$bundle/Contents
                native=$contents/MacOS/Memoria.Launcher
                data=$contents/Resources/Data
                mkdir -p "$contents/MacOS" "$data"
                cp "$packaging/Info.plist" "$contents/Info.plist"
                ;;
        esac
        printf '%s\n' "$build_id" > "$data/build-id"
        cat > "$root/$updater" <<'SH'
#!/bin/sh
set -eu
directory=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
if [ "${1:-}" = --install-update-v2 ]; then
    [ "$#" -ge 5 ] && [ "$2" = "$destination" ] && [ "$3" = "$expected_rid" ] && [ "$5" = --launch ] || exit 1
    installed=$2
    runtime=$3
    case "$3" in
        linux-*) source_root=${directory%/Bootstrap Tools}; metadata=$source_root/Data/build-id ;;
        osx-*) source_root=${directory%/Contents/*}; metadata=$source_root/Contents/Resources/Data/build-id ;;
        *) exit 1 ;;
    esac
    [ "$(cat "$metadata")" = "$4" ] && [ "$4" = "$expected_build" ] || exit 1
    case "$source_root" in */.memoria-install.*/payload*) ;; *) exit 1 ;; esac
    printf '%s\n' "$4" >> "$HOME/updater-runs"
    if [ "$updater_success" != yes ]; then
        printf '%s\n' 'Fixture updater rejected installation.' >&2
        exit 17
    fi
    shift 5
    mkdir -p "$installed"
    cp -R "$source_root/." "$installed/"
    if [ "${0##*/}" = 'Install Helper' ]; then
        helper="$directory/${0##*/}"
        rm -f -- "$installed/${helper#"$source_root/"}"
    fi
    if [ "$runtime" = linux-x64 ]; then
        cd "$installed"
        if ! sh Data/Desktop/install-desktop.sh; then
            printf '%s\n' 'Could not register the desktop entry.' >&2
        fi
        exec ./Memoria.Launcher "$@"
    fi
    open "$installed"
else
    printf '%s/%s\n' "$directory" "${0##*/}" >> "$HOME/launched"
    printf '%s\n' "$(pwd -P)" "$@" >> "$HOME/launch-context"
fi
SH
        chmod 755 "$root/$updater"
        if [ "$release" != "$bridge" ]; then
            cp "$root/$updater" "$native"
        fi
        case "$release" in
            "$bridge") archive=Memoria-FF8-$rid.tar.gz ;;
            "$modern") archive="Memoria-package-$rid-v1.zip" ;;
            nightly) archive="Memoria-package-$rid-nightly.zip" ;;
        esac
        artifact=$fixtures/$release/$archive
        create_archive "$root" "$artifact"
        printf '%s    {"rid":"%s","name":"%s","url":"%s/releases/download/%s/%s","size":%s,"sha256":"%s","updater":"%s"}' "$separator" "$rid" "$archive" "$repo" "$release" "$archive" "$(wc -c < "$artifact" | tr -d '[:space:]')" "$(digest "$artifact")" "$updater" >> "$manifest"
        separator=$(printf ',\n ')
    done
    printf ',\n    {"name":"install.sh","url":"%s/releases/download/%s/install.sh","size":1,"sha256":"%064d"}\n  ]\n}\n' "$repo" "$release" 0 >> "$manifest"
done

bad_mode_root=$temporary/invalid-mode
mkdir -p "$bad_mode_root/Wrapped payload/Bootstrap Tools"
printf '%s\n' 'invalid updater' > "$bad_mode_root/Wrapped payload/Bootstrap Tools/Install Helper"
chmod 644 "$bad_mode_root/Wrapped payload/Bootstrap Tools/Install Helper"
create_archive "$bad_mode_root" "$fixtures/bad-mode.zip"

bad_link_root="$temporary/$modern/linux-x64"
if command -v zip >/dev/null 2>&1; then
    ln -s 'Wrapped payload' "$bad_link_root/link-entry"
    create_archive "$bad_link_root" "$fixtures/bad-link.zip"
else
    cp "$fixtures/$modern/Memoria-package-linux-x64-v1.zip" "$fixtures/bad-link.zip"
    python -c '
from stat import S_IFLNK
from sys import argv
from zipfile import ZipFile, ZipInfo

with ZipFile(argv[1], "a") as archive:
    entry = ZipInfo("link-entry")
    entry.create_system = 3
    entry.external_attr = (S_IFLNK | 0o777) << 16
    archive.writestr(entry, "Wrapped payload")
' "$fixtures/bad-link.zip"
fi

cat > "$temporary/bin/uname" <<'SH'
#!/bin/sh
case ${1:--s} in
    -s) echo "$kernel" ;;
    -m) echo "$machine" ;;
    *) exit 1 ;;
esac
SH
cat > "$temporary/bin/sw_vers" <<'SH'
#!/bin/sh
[ "$*" = '-productVersion' ] && echo "$mac_version"
SH
cat > "$temporary/bin/sysctl" <<'SH'
#!/bin/sh
[ "$*" = '-n hw.optional.arm64' ] && echo "$has_arm64"
SH
cat > "$temporary/bin/curl" <<'SH'
#!/bin/sh
set -eu
output=''
url=''
while [ "$#" -gt 0 ]; do
    case $1 in
        -o|--output) shift; output=$1 ;;
        https://*) url=$1 ;;
    esac
    shift
done
printf '%s\n' "$url" >> "$HOME/downloads"
[ -n "$output" ] || exit 22
case "$url" in
    "$repo/releases/latest/download/updates-v2.json") cp "$HOME/pointer.json" "$output" ;;
    "$repo/releases/download/$release/release-artifacts.json")
        cp "$HOME/manifest.json" "$output"
        [ "$transfer" != corrupt-manifest ] || printf x >> "$output"
        ;;
    "$expected_url")
        case "$transfer" in
            offline) exit 7 ;;
            interrupted) printf partial > "$output"; exit 18 ;;
            bad-mode|bad-link) cp "$fixtures/$transfer.zip" "$output" ;;
            *)
                cp "$fixtures/$release/${url##*/}" "$output"
                case "$transfer" in
                    corrupt) printf x | dd of="$output" bs=1 count=1 conv=notrunc 2>/dev/null ;;
                    wrong-size) printf x >> "$output" ;;
                esac
                ;;
        esac
        ;;
    *) exit 22 ;;
esac
SH
cat > "$temporary/bin/codesign" <<'SH'
#!/bin/sh
set -eu
case " $* " in *' --verify '*) ;; *) exit 1 ;; esac
case " $* " in *' --deep '*) ;; *) exit 1 ;; esac
case " $* " in *' --strict '*) ;; *) exit 1 ;; esac
for bundle do :; done
[ -f "$bundle/Contents/Info.plist" ] || exit 1
printf 'verified\n' >> "$HOME/signature-checks"
printf '%s\n' "$bundle" >> "$HOME/signed-paths"
[ "$signature_valid" = yes ]
SH
cat > "$temporary/bin/open" <<'SH'
#!/bin/sh
set -eu
for bundle do :; done
[ -f "$bundle/Contents/Info.plist" ] || exit 1
printf '%s\n' "$bundle" >> "$HOME/launched"
SH
cat > "$temporary/bin/xdg-user-dir" <<'SH'
#!/bin/sh
[ "$#" -eq 1 ] && [ "$1" = DESKTOP ] || exit 1
printf '%s\n' "$HOME/Desktop"
SH
cat > "$temporary/bin/holo-add-to-steam" <<'SH'
#!/bin/sh
set -eu
[ "$#" -eq 1 ] && [ -f "$1" ] || exit 1
printf '%s\n' "$1" >> "$HOME/steam-requests"
SH
cat > "$temporary/bin/pgrep" <<'SH'
#!/bin/sh
[ "$*" = "-u $(id -u) -x steam" ] && [ "$steam_running" = yes ]
SH
if ! command -v flock >/dev/null 2>&1; then
    # macOS also exercises the Linux branch with mocks.
    printf '%s\n' '#!/bin/sh' 'exit 0' > "$temporary/bin/flock"
fi
if ! command -v sha256sum >/dev/null 2>&1; then
    printf '%s\n' '#!/bin/sh' 'exec shasum -a 256 "$@"' > "$temporary/bin/sha256sum"
fi
chmod +x "$temporary/bin/"*
PATH=$temporary/bin:$PATH
export PATH HOME XDG_DATA_HOME kernel machine has_arm64 mac_version transfer signature_valid steam_running
export release destination expected_url expected_rid expected_build updater_success

select_release() {
    release=$1
    case "$release" in
        "$bridge") expected_build=$bridge_id; asset=Memoria-FF8-$expected_rid.tar.gz ;;
        "$modern") expected_build=$modern_id; asset="Memoria-package-$expected_rid-v1.zip" ;;
        nightly) expected_build=$nightly_id; asset="Memoria-package-$expected_rid-nightly.zip" ;;
    esac
    expected_url="$repo/releases/download/$release/$asset"
    cp "$fixtures/$release/release-artifacts.json" "$HOME/manifest.json"
    case "$transfer" in
        bad-mode|bad-link)
            sed -e "s/$(digest "$fixtures/$release/$asset")/$(digest "$fixtures/$transfer.zip")/" \
                -e "s/\"size\":$(wc -c < "$fixtures/$release/$asset" | tr -d '[:space:]'),/\"size\":$(wc -c < "$fixtures/$transfer.zip" | tr -d '[:space:]'),/" \
                "$fixtures/$release/release-artifacts.json" > "$HOME/manifest.json"
            ;;
        bad-updater)
            sed 's#"updater":"Wrapped payload/Bootstrap Tools/Install Helper"#"updater":"../Memoria.Launcher"#' "$fixtures/$release/release-artifacts.json" > "$HOME/manifest.json"
            ;;
        foreign-archive)
            sed 's#github.com/Albeoris/#example.invalid/Albeoris/#g' "$fixtures/$release/release-artifacts.json" > "$HOME/manifest.json"
            ;;
    esac
    duplicate=''
    if [ "$transfer" = duplicate-pointer ]; then
        duplicate='"schemaVersion":2,'
    fi
    stable_tag=$release
    stable_build=$expected_build
    stable_manifest="$HOME/manifest.json"
    if [ "$release" = nightly ]; then
        stable_tag=$modern
        stable_build=$modern_id
        stable_manifest="$fixtures/$modern/release-artifacts.json"
    fi
    printf '{%s"schemaVersion":2,"channels":{"nightly":{"tag":"nightly","buildId":"%s","manifestUrl":"%s/releases/download/nightly/release-artifacts.json","sha256":"%s"},"release":{"tag":"%s","buildId":"%s","manifestUrl":"%s/releases/download/%s/release-artifacts.json","sha256":"%s"}}}\n' \
        "$duplicate" "$nightly_id" "$repo" "$(digest "$fixtures/nightly/release-artifacts.json")" \
        "$stable_tag" "$stable_build" "$repo" "$stable_tag" "$(digest "$stable_manifest")" > "$HOME/pointer.json"
    if [ "$transfer" = malformed-pointer ]; then
        printf '\\x' >> "$HOME/pointer.json"
    fi
}

scenario() {
    HOME="$temporary/$1 home"
    XDG_DATA_HOME="$HOME/menu data"
    mkdir -p "$HOME"
    kernel=$2
    machine=$3
    expected_rid=$4
    has_arm64=${5:-0}
    mac_version=26.0
    transfer=normal
    signature_valid=yes
    steam_running=yes
    updater_success=yes
    installer="$packaging/install.sh"
    if [ "$kernel" = Linux ]; then
        destination=$HOME/Games/Memoria-FF8
        launch_target=$destination/Memoria.Launcher
        mkdir "$HOME/Desktop"
    else
        destination=$HOME/Applications/Memoria.FF8.app
        launch_target=$destination
    fi
    select_release "$modern"
}

install() {
    /bin/sh "$installer" "$@"
}

expect_failure() {
    if install > "$HOME/error" 2>&1; then
        fail "$1 unexpectedly succeeded"
    else
        status=$?
    fi
    [ "$status" -eq "${3:-1}" ] || fail "$1 returned the wrong exit status"
    grep -F "$2" "$HOME/error" >/dev/null || { cat "$HOME/error" >&2; fail "wrong failure for $1"; }
    [ ! -e "$HOME/launched" ] || fail "$1 launched an application"
    [ -z "$(find "${destination%/*}" -maxdepth 1 -name '.memoria-install.*' 2>/dev/null)" ] || fail "$1 left staging files"
}

check_success() {
    [ "$(cat "$HOME/updater-runs")" = "$expected_build" ] || fail 'wrong downloaded updater'
    [ "$(tail -n 1 "$HOME/downloads")" = "$expected_url" ] || fail 'wrong release archive'
    [ "$(cat "$HOME/launched")" = "$launch_target" ] || fail 'wrong launcher'
}

install_and_upgrade() {
    select_release "$bridge"
    install
    check_success
    if [ "$kernel" = Linux ]; then
        desktop=$XDG_DATA_HOME/applications/org.memoria.ff8.desktop
        grep -F "$destination/Data/Desktop/install-desktop.sh" "$desktop" >/dev/null || fail 'desktop entry points outside the installed package'
        [ "$(cat "$HOME/steam-requests")" = "$desktop" ] || fail 'did not submit the menu entry to the SteamOS helper'
        cmp "$desktop" "$HOME/Desktop/org.memoria.ff8.desktop" || fail 'did not create a desktop copy'
    else
        [ "$(cat "$HOME/signature-checks")" = verified ] || fail 'missing bundle signature check'
    fi
    printf 'player data\n' > "$destination/keep"
    select_release "$modern"
    install 'two words' '' '$dollar %value'
    [ "$(grep -c '/releases/latest/download/updates-v2.json$' "$HOME/downloads")" -eq 2 ] || fail 'upgrade did not re-read the stable release pointer'
    [ "$(tail -n 1 "$HOME/updater-runs")" = "$modern_id" ] || fail 'upgrade did not run the downloaded updater'
    [ "$(wc -l < "$HOME/launched")" -eq 2 ] && [ "$(tail -n 1 "$HOME/launched")" = "$launch_target" ] || fail 'wrong repeated launch'
    [ "$(cat "$destination/keep")" = 'player data' ] || fail 'upgrade replaced user data'
    [ -z "$(find "$destination" -name 'Install Helper' -type f)" ] || fail 'the updater helper was installed as part of the launcher'
    if [ "$kernel" = Linux ]; then
        [ "$(cat "$HOME/steam-requests")" = "$desktop" ] || fail 'upgrade submitted a duplicate Steam request'
        printf '%s\n' "$destination" "$destination" 'two words' '' '$dollar %value' > "$HOME/expected-context"
        cmp "$HOME/expected-context" "$HOME/launch-context" || fail 'upgrade changed the launcher arguments or directory'
    else
        grep -F '/Wrapped payload/Verified App.app' "$HOME/signed-paths" >/dev/null || fail 'signature check did not use the enclosing app'
    fi
}

scenario linux Linux x86_64 linux-x64
install_and_upgrade
scenario intel Darwin x86_64 osx-x64
install_and_upgrade
scenario silicon Darwin arm64 osx-arm64 1
install_and_upgrade
scenario translated Darwin x86_64 osx-arm64 1
install
check_success
scenario fresh Linux x86_64 linux-x64
install
check_success
cp "$HOME/pointer.json" "$temporary/shared-pointer.json"

scenario nightly Linux x86_64 linux-x64
select_release nightly
cmp "$HOME/pointer.json" "$temporary/shared-pointer.json" || fail 'stable and nightly were not tested against the same pointer'
installer="$temporary/nightly-install.sh"
sed 's/^channel=release$/channel=nightly/' "$packaging/install.sh" > "$installer"
sed 's/"tag":"nightly"/"tag":"v1.0.0"/' "$temporary/shared-pointer.json" > "$HOME/pointer.json"
expect_failure 'wrong nightly tag' 'update pointer has no valid nightly entry'
cp "$temporary/shared-pointer.json" "$HOME/pointer.json"
install
check_success

scenario invalid Linux x86_64 linux-x64
for transfer in interrupted corrupt-manifest wrong-size corrupt bad-updater bad-mode bad-link foreign-archive duplicate-pointer malformed-pointer; do
    select_release "$modern"
    case "$transfer" in
        interrupted) error='Could not download the release archive' ;;
        corrupt-manifest) error='manifest failed SHA-256' ;;
        wrong-size) error='archive size does not match' ;;
        corrupt) error='archive failed SHA-256' ;;
        bad-updater) error='updater path is not a safe relative file path' ;;
        bad-mode|bad-link) error='unsupported entry types or its updater is not executable' ;;
        foreign-archive) error='archive URL does not match' ;;
        duplicate-pointer|malformed-pointer) error='update pointer has no valid release entry' ;;
    esac
    expect_failure "$transfer" "$error"
    [ ! -e "$destination" ] && [ ! -e "$HOME/updater-runs" ] || fail "$transfer reached the updater"
done
transfer=normal
select_release "$modern"
install
check_success

scenario unsigned Darwin arm64 osx-arm64 1
signature_valid=no
expect_failure 'failed signature verification' 'failed signature verification'
[ -s "$HOME/signature-checks" ] && [ ! -e "$destination" ] || fail 'failed signature check left an installation'
[ ! -e "$HOME/updater-runs" ] || fail 'updater ran before signature verification'

scenario oldmac Darwin x86_64 osx-x64
mac_version=15.7
expect_failure 'unsupported macOS' 'requires macOS 26'
[ ! -e "$HOME/downloads" ] || fail 'download on unsupported macOS'
scenario armlinux Linux aarch64 linux-x64
expect_failure 'unsupported Linux architecture' 'requires x64 hardware'
[ ! -e "$HOME/downloads" ] || fail 'download on unsupported Linux architecture'

scenario existing Linux x86_64 linux-x64
mkdir -p "$destination"
printf 'existing\n' > "$destination/keep"
updater_success=no
expect_failure 'updater rejected an occupied destination' 'Fixture updater rejected installation' 17
[ "$(cat "$destination/keep")" = existing ] || fail 'installer changed an occupied destination'

scenario registration-failure Linux x86_64 linux-x64
XDG_DATA_HOME=relative install > "$HOME/registration-output" 2>&1
grep -F 'Could not register the desktop entry' "$HOME/registration-output" >/dev/null || fail 'missing desktop registration warning'
check_success

scenario steam-closed Linux x86_64 linux-x64
steam_running=no install > "$HOME/registration-output" 2>&1
grep -F 'Open Steam in Desktop Mode' "$HOME/registration-output" >/dev/null || fail 'missing Steam startup instruction'
[ ! -e "$HOME/steam-requests" ] || fail 'requested registration with Steam closed'
check_success
steam_running=yes install
[ "$(cat "$HOME/steam-requests")" = "$XDG_DATA_HOME/applications/org.memoria.ff8.desktop" ] || fail 'did not request registration after Steam started'

printf '%s\n' 'Unix installer checks passed.'
