#!/bin/sh
set -eu

packaging=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
temporary=$(mktemp -d)
temporary=$(CDPATH= cd -- "$temporary" && pwd -P)
trap 'rm -rf -- "$temporary"' EXIT
trap 'exit 1' HUP INT TERM
fixtures=$temporary/fixtures
mkdir -p "$fixtures" "$temporary/bin"
export fixtures

fail() {
    printf 'Unix installer test failed: %s\n' "$*" >&2
    exit 1
}

for rid in linux-x64 osx-x64 osx-arm64; do
    root=$temporary/$rid
    case $rid in
        linux-*)
            data=$root/Data
            launcher=$root/Memoria.Launcher
            mkdir -p "$data/Desktop"
            cp "$packaging/install-desktop.sh" "$data/Desktop/install-desktop.sh"
            chmod 644 "$data/Desktop/install-desktop.sh"
            touch "$data/Desktop/application.png"
            ;;
        osx-*)
            contents=$root/Memoria.FF8.app/Contents
            data=$contents/Resources/Data
            launcher=$contents/MacOS/Memoria.Launcher
            mkdir -p "$contents/MacOS" "$data"
            cp "$packaging/Info.plist" "$contents/Info.plist"
            ;;
    esac
    printf '{"RuntimeIdentifier":"%s"}\n' "$rid" > "$data/distribution.json"
    cat > "$launcher" <<'SH'
#!/bin/sh
set -eu
directory=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
printf '%s/%s\n' "$directory" "${0##*/}" >> "$HOME/launched"
printf '%s\n' "$(pwd -P)" "$@" >> "$HOME/launch-context"
SH
    chmod 755 "$launcher"
    (cd "$root" && tar -czf "$fixtures/Memoria-FF8-$rid.tar.gz" *)
done
touch "$temporary/linux-x64/Data/extra-file"
(cd "$temporary/linux-x64" && tar -czf "$fixtures/changed.tar.gz" *)

digest() {
    shasum -a 256 "$fixtures/Memoria-FF8-$1.tar.gz" | cut -d ' ' -f 1
}
release=v1.2.3
sed -e "s/@RELEASE_TAG@/$release/g" \
    -e "s/@LINUX_X64_SHA256@/$(digest linux-x64)/g" \
    -e "s/@OSX_X64_SHA256@/$(digest osx-x64)/g" \
    -e "s/@OSX_ARM64_SHA256@/$(digest osx-arm64)/g" \
    "$packaging/install.sh" > "$temporary/install.sh"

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
[ "$url" = "$expected_url" ] && [ -n "$output" ] || exit 22
case $transfer in
    offline) exit 7 ;;
    interrupted) printf 'partial' > "$output"; exit 18 ;;
    corrupt) cp "$fixtures/changed.tar.gz" "$output"; exit ;;
    slow) sleep 1 ;;
esac
cp "$fixtures/${url##*/}" "$output"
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
printf '%s\n' '#!/bin/sh' 'exit 1' > "$temporary/bin/steamos-add-to-steam"
cat > "$temporary/bin/pgrep" <<'SH'
#!/bin/sh
[ "$*" = "-u $(id -u) -x steam" ] && [ "$steam_running" = yes ]
SH
real_flock=yes
if ! command -v flock >/dev/null 2>&1; then
    # macOS also exercises the Linux branch with mocks.
    printf '%s\n' '#!/bin/sh' 'exit 0' > "$temporary/bin/flock"
    real_flock=no
fi
if ! command -v sha256sum >/dev/null 2>&1; then
    # macOS ships shasum. Provide its Linux equivalent for the simulated Linux run.
    printf '%s\n' '#!/bin/sh' 'exec shasum -a 256 "$@"' > "$temporary/bin/sha256sum"
fi
chmod +x "$temporary/bin/"*
PATH=$temporary/bin:$PATH
export PATH HOME XDG_DATA_HOME expected_url kernel machine has_arm64 mac_version transfer signature_valid steam_running

scenario() {
    HOME="$temporary/$1 home"
    XDG_DATA_HOME="$HOME/menu data"
    mkdir -p "$HOME"
    kernel=$2
    machine=$3
    expected_url="https://github.com/Albeoris/Memoria.FF8/releases/download/$release/Memoria-FF8-$4.tar.gz"
    has_arm64=${5:-0}
    mac_version=26.0
    transfer=normal
    signature_valid=yes
    steam_running=yes
    if [ "$kernel" = Linux ]; then
        destination=$HOME/Games/Memoria-FF8
        launch_target=$destination/Memoria.Launcher
        mkdir "$HOME/Desktop"
    else
        destination=$HOME/Applications/Memoria.FF8.app
        launch_target=$destination
    fi
}

install() {
    /bin/sh "$temporary/install.sh" "$@"
}

expect_failure() {
    if install; then
        fail "$1 unexpectedly succeeded"
    fi
    [ ! -e "$HOME/launched" ] || fail "$1 launched an application"
}

install_and_reopen() {
    install
    [ "$(cat "$HOME/downloads")" = "$expected_url" ] || fail 'wrong release archive'
    [ "$(cat "$HOME/launched")" = "$launch_target" ] || fail 'wrong initial launcher'
    if [ "$kernel" = Linux ]; then
        desktop=$XDG_DATA_HOME/applications/org.memoria.ff8.desktop
        grep -F "$destination/Data/Desktop/install-desktop.sh" "$desktop" >/dev/null || fail 'desktop entry points outside the installed package'
        [ "$(cat "$HOME/steam-requests")" = "$desktop" ] || fail 'did not submit the menu entry to the SteamOS helper'
        cmp "$desktop" "$HOME/Desktop/org.memoria.ff8.desktop" || fail 'did not create a desktop copy'
        [ "$(cat "$HOME/launch-context")" = "$destination" ] || fail 'launcher did not start in the installed package'
    else
        [ "$(cat "$HOME/signature-checks")" = verified ] || fail 'missing bundle signature check'
    fi
    printf 'player data\n' > "$destination/keep"
    transfer=offline
    install 'two words' '' '$dollar %value'
    [ "$(cat "$HOME/downloads")" = "$expected_url" ] || fail 'reopening attempted a download'
    [ "$(wc -l < "$HOME/launched")" -eq 2 ] && [ "$(tail -n 1 "$HOME/launched")" = "$launch_target" ] || fail 'wrong repeated launch'
    [ "$(cat "$destination/keep")" = 'player data' ] || fail 'reopening replaced user data'
    if [ "$kernel" = Linux ]; then
        [ "$(cat "$HOME/steam-requests")" = "$desktop" ] || fail 'reopening submitted a duplicate Steam request'
        printf '%s\n' "$destination" "$destination" 'two words' '' '$dollar %value' > "$HOME/expected-context"
        cmp "$HOME/expected-context" "$HOME/launch-context" || fail 'reopening changed the launcher arguments or directory'
    fi
}

scenario linux Linux x86_64 linux-x64
install_and_reopen
scenario intel Darwin x86_64 osx-x64
install_and_reopen
scenario silicon Darwin arm64 osx-arm64 1
install_and_reopen
scenario translated Darwin x86_64 osx-arm64 1
install_and_reopen

scenario retry Linux x86_64 linux-x64
for transfer in interrupted corrupt; do
    expect_failure "$transfer transfer"
    [ ! -e "$destination" ] || fail "$transfer transfer left an installation"
    [ -z "$(ls -A "${destination%/*}")" ] || fail "$transfer transfer left staging files"
done
transfer=normal
install
[ "$(cat "$HOME/launched")" = "$launch_target" ] || fail 'retry after failed transfers'

scenario unsigned Darwin arm64 osx-arm64 1
signature_valid=no
expect_failure 'failed signature verification'
[ -s "$HOME/signature-checks" ] && [ ! -e "$destination" ] || fail 'failed signature check left an installation'

scenario oldmac Darwin x86_64 osx-x64
mac_version=15.7
expect_failure 'unsupported macOS'
[ ! -e "$HOME/downloads" ] || fail 'download on unsupported macOS'
scenario armlinux Linux aarch64 linux-x64
expect_failure 'unsupported Linux architecture'
[ ! -e "$HOME/downloads" ] || fail 'download on unsupported Linux architecture'

scenario existing Linux x86_64 linux-x64
mkdir -p "$destination"
printf 'existing\n' > "$destination/keep"
expect_failure 'occupied destination'
[ "$(cat "$destination/keep")" = existing ] || fail 'installer changed an occupied destination'

scenario registration-failure Linux x86_64 linux-x64
XDG_DATA_HOME=relative install > "$HOME/registration-output" 2>&1
grep -F 'Could not register the desktop entry' "$HOME/registration-output" >/dev/null || fail 'missing desktop registration warning'
[ "$(cat "$HOME/launched")" = "$launch_target" ] || fail 'desktop registration failure prevented launch'

scenario steam-closed Linux x86_64 linux-x64
steam_running=no install > "$HOME/registration-output" 2>&1
grep -F 'Open Steam in Desktop Mode' "$HOME/registration-output" >/dev/null || fail 'missing Steam startup instruction'
[ ! -e "$HOME/steam-requests" ] || fail 'requested registration with Steam closed'
[ "$(cat "$HOME/launched")" = "$launch_target" ] || fail 'closed Steam prevented launch'
steam_running=yes install
[ "$(cat "$HOME/steam-requests")" = "$XDG_DATA_HOME/applications/org.memoria.ff8.desktop" ] || fail 'did not request registration after Steam started'

scenario concurrent Linux x86_64 linux-x64
transfer=slow
install &
first=$!
attempt=0
while [ ! -f "$HOME/downloads" ] && [ "$attempt" -lt 100 ]; do
    sleep 0.05
    attempt=$((attempt + 1))
done
[ -f "$HOME/downloads" ] || fail 'first concurrent install never started a download'
install || fail 'second concurrent installation failed'
wait "$first" || fail 'first concurrent installation failed'
[ "$(wc -l < "$HOME/launched")" -eq 2 ] || fail 'both concurrent installers should launch'
transfer=offline
install
[ "$(tail -n 1 "$HOME/launched")" = "$launch_target" ] || fail 'overlapping installations left an unusable launcher'
[ "$(find "$destination" -name Memoria.Launcher | wc -l)" -eq 1 ] || fail 'overlapping installations nested the package'
if [ "$real_flock" = yes ]; then
    [ "$(cat "$HOME/steam-requests")" = "$XDG_DATA_HOME/applications/org.memoria.ff8.desktop" ] || fail 'overlapping installations submitted duplicate Steam requests'
fi

printf '%s\n' 'Unix installer checks passed.'
