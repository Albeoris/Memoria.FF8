#!/bin/sh
set -eu
source_directory=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
temporary=$(mktemp -d)
trap 'rm -rf -- "$temporary"' EXIT
trap 'exit 1' HUP INT TERM

fail() {
    printf 'Linux desktop registration test failed: %s\n' "$*" >&2
    exit 1
}

# Give the installer only known tools so it cannot reach the user's Steam or XDG setup.
bin=$temporary/bin
mkdir "$bin"
for command in chmod dirname flock grep id mkdir mktemp mv rm rmdir sed; do
    ln -s "$(command -v "$command")" "$bin/$command"
done
register() {
    PATH="$bin" /bin/sh "$package/Data/Desktop/install-desktop.sh" "$@"
}

# Exercise both desktop-entry string escaping and Exec argument quoting.
package="$temporary/portable space \"quote\" \$dollar \`tick\` %percent \\slash 'single'"
export HOME="$temporary/test home"
export XDG_DATA_HOME="$temporary/menu data"
export MEMORIA_DESKTOP_TEST_OUTPUT="$temporary/launched"
export MEMORIA_TEST_DESKTOP="$temporary/Configured Desktop"
export MEMORIA_STEAM_EXIT=0
entry=org.memoria.ff8.desktop
desktop=$XDG_DATA_HOME/applications/$entry
copy=$MEMORIA_TEST_DESKTOP/$entry
mkdir -p -- "$package/Data/Desktop" "$HOME" "$MEMORIA_TEST_DESKTOP"
cp -- "$source_directory/install-desktop.sh" "$package/Data/Desktop/install-desktop.sh"
chmod 644 -- "$package/Data/Desktop/install-desktop.sh"
cat > "$package/Memoria.Launcher" <<'SH'
#!/bin/sh
set -eu
printf '%s\n' "$0" "$(pwd -P)" "$@" > "$MEMORIA_DESKTOP_TEST_OUTPUT.tmp"
mv -- "$MEMORIA_DESKTOP_TEST_OUTPUT.tmp" "$MEMORIA_DESKTOP_TEST_OUTPUT"
SH
chmod 755 -- "$package/Memoria.Launcher"
printf '%s\n' 'synthetic icon fixture' > "$package/Data/Desktop/application.png"

# Neither optional utility is present.
register
[ "$(stat -c '%a' "$desktop")" = 644 ] || fail 'wrong applications menu permissions'
[ ! -e "$copy" ] || fail 'copied to an unconfigured desktop'
grep -Fx 'StartupWMClass=org.memoria.ff8' "$desktop" >/dev/null || fail 'wrong window class'
if command -v desktop-file-validate >/dev/null 2>&1; then
    desktop-file-validate "$desktop"
fi
gio launch "$desktop"
attempt=0
while [ ! -f "$MEMORIA_DESKTOP_TEST_OUTPUT" ] && [ "$attempt" -lt 50 ]; do
    sleep 0.1
    attempt=$((attempt + 1))
done
printf '%s\n' "$package/Memoria.Launcher" "$package" > "$temporary/expected"
cmp "$temporary/expected" "$MEMORIA_DESKTOP_TEST_OUTPUT" || fail 'desktop entry did not launch in the package directory'
register --launch 'two words' '' '"quoted"' '$dollar %value \slash'
printf '%s\n' 'two words' '' '"quoted"' '$dollar %value \slash' >> "$temporary/expected"
cmp "$temporary/expected" "$MEMORIA_DESKTOP_TEST_OUTPUT" || fail 'launcher did not preserve arguments'

cat > "$bin/xdg-user-dir" <<'SH'
#!/bin/sh
[ "$#" -eq 1 ] && [ "$1" = DESKTOP ] || exit 1
printf '%s\n' "$MEMORIA_TEST_DESKTOP"
SH
chmod 755 "$bin/xdg-user-dir"
printf '%s\n' 'existing file' > "$temporary/unrelated"
ln -s "$temporary/unrelated" "$copy"
register
[ ! -L "$copy" ] && [ "$(stat -c '%a' "$copy")" = 755 ] || fail 'wrong desktop copy or permissions'
[ "$(cat "$temporary/unrelated")" = 'existing file' ] || fail 'overwrote a desktop symlink target'
cmp "$desktop" "$copy" || fail 'menu entry and desktop copy differ'
MEMORIA_TEST_DESKTOP="$HOME/" register
[ ! -e "$HOME/$entry" ] || fail 'copied to a disabled desktop'
MEMORIA_TEST_DESKTOP="$XDG_DATA_HOME/applications" register
[ "$(stat -c '%a' "$desktop")" = 644 ] || fail 'changed menu permissions when desktop aliases applications'
MEMORIA_TEST_DESKTOP="$HOME/new desktop" register
[ "$(stat -c '%a' "$HOME/new desktop/$entry")" = 755 ] || fail 'did not create the configured desktop folder'
MEMORIA_TEST_DESKTOP="$temporary/unrelated/blocked" register > "$temporary/desktop-warning" 2>&1
grep -F 'Could not create the optional desktop shortcut' "$temporary/desktop-warning" >/dev/null || fail 'missing warning for failed desktop directory creation'
rm -- "$copy"
mkdir -- "$copy"
register > "$temporary/desktop-warning" 2>&1
grep -F 'Could not create the optional desktop shortcut' "$temporary/desktop-warning" >/dev/null || fail 'missing warning for failed desktop copy'
[ -z "$(ls -A "$copy")" ] || fail 'wrote inside an existing directory'
rmdir -- "$copy"

cat > "$bin/steamos-add-to-steam" <<'SH'
#!/bin/sh
set -eu
[ "$#" -eq 1 ] && [ -f "$1" ] && [ "${1##*/}" = org.memoria.ff8.desktop ] || exit 2
printf '%s\n' "$1" >> "$HOME/steam-requests"
exit "$MEMORIA_STEAM_EXIT"
SH
chmod 755 "$bin/steamos-add-to-steam"
cat > "$bin/pgrep" <<'SH'
#!/bin/sh
[ "$*" = "-u $(id -u) -x steam" ]
SH
chmod 755 "$bin/pgrep"
MEMORIA_STEAM_EXIT=1 register > "$temporary/steam-warning" 2>&1
grep -F 'Could not complete the Steam shortcut request' "$temporary/steam-warning" >/dev/null || fail 'missing warning for failed Steam request'
register > "$temporary/steam-retry"
grep -F 'Requested the Memoria FF8 shortcut' "$temporary/steam-retry" >/dev/null || fail 'missing successful dispatch message'
[ "$(wc -l < "$HOME/steam-requests")" -eq 2 ] || fail 'did not retry failed Steam request'
register
[ "$(wc -l < "$HOME/steam-requests")" -eq 2 ] || fail 'automatic registration submitted a duplicate'
[ "$(tail -n 1 "$HOME/steam-requests")" = "$desktop" ] || fail 'submitted the wrong Steam shortcut'
cp "$bin/steamos-add-to-steam" "$bin/holo-add-to-steam"
# Keep both helpers discoverable and make a legacy dispatch distinguishable.
printf '%s\n' '#!/bin/sh' 'exit 1' > "$bin/steamos-add-to-steam"

moved="$temporary/moved portable package"
mv "$package" "$moved"
package=$moved
register
[ "$(wc -l < "$HOME/steam-requests")" -eq 2 ] || fail 'moving the package submitted a duplicate'
grep -F "$package/Data/Desktop/install-desktop.sh" "$desktop" >/dev/null || fail 'move left a stale menu entry'
cmp "$desktop" "$copy" || fail 'move left a stale desktop copy'
register --add-to-steam
[ "$(wc -l < "$HOME/steam-requests")" -eq 3 ] || fail 'explicit Steam registration did not resubmit'

unsafe="$temporary/unsafe \"data"
mkdir "$unsafe"
ln -s "$unsafe" "$temporary/data-alias"
XDG_DATA_HOME="$temporary/data-alias" register > "$temporary/steam-path-warning" 2>&1
grep -F 'cannot be passed safely' "$temporary/steam-path-warning" >/dev/null || fail 'missing warning for unsafe helper path'
[ -f "$unsafe/applications/$entry" ] || fail 'unsafe helper path disabled menu registration'
[ "$(wc -l < "$HOME/steam-requests")" -eq 3 ] || fail 'sent an unsafe canonical path to SteamOS'

localized="$temporary/Données du joueur's"
XDG_DATA_HOME="$localized" register
[ "$(tail -n 1 "$HOME/steam-requests")" = "$localized/applications/$entry" ] || fail 'did not submit a localized menu path'

if XDG_DATA_HOME=relative register; then
    fail 'accepted relative XDG_DATA_HOME'
fi
chmod 644 "$package/Memoria.Launcher"
if register > "$temporary/launcher-warning" 2>&1; then
    fail 'accepted a nonexecutable launcher'
fi
grep -F 'chmod +x ./Memoria.Launcher' "$temporary/launcher-warning" >/dev/null || fail 'missing launcher permission recovery instruction'
rm -- "$package/Memoria.Launcher"
if register; then
    fail 'accepted an incomplete package'
fi
printf '%s\n' 'Linux desktop registration checks passed.'
