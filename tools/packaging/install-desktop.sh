#!/bin/sh
set -eu

# Run with sh; portable package resources intentionally retain mode 0644.
CDPATH= cd -P -- "$(dirname -- "$0")/../.."
package=$PWD
if [ "${1:-}" = '--launch' ]; then
    shift
    exec "$package/Memoria.Launcher" "$@"
fi
case $#:${1:-} in
    0:|1:--add-to-steam) ;;
    *) printf '%s\n' 'Usage: sh Data/Desktop/install-desktop.sh [--add-to-steam]' >&2; exit 1 ;;
esac
applications=${XDG_DATA_HOME:-"$HOME/.local/share"}/applications
case "$applications" in
    /*) ;;
    *) printf '%s\n' 'XDG_DATA_HOME must be an absolute path.' >&2; exit 1 ;;
esac

has_control_characters() {
    # grep treats newlines as record separators.
    case "$1" in
        *'
'*) return 0 ;;
    esac
    printf '%s' "$1" | LC_ALL=C grep -q '[[:cntrl:]]'
}

if has_control_characters "$package$applications"; then
    printf '%s\n' 'Package and desktop paths must not contain control characters.' >&2
    exit 1
fi
if [ ! -f "$package/Memoria.Launcher" ] || [ ! -f "$package/Data/Desktop/application.png" ]; then
    printf '%s\n' 'Run this installer from the complete extracted Memoria FF8 package.' >&2
    exit 1
fi
if [ ! -x "$package/Memoria.Launcher" ]; then
    printf '%s\n' 'Memoria.Launcher is not executable. Restore its mode with chmod +x ./Memoria.Launcher or re-extract the archive with tar.' >&2
    exit 1
fi

# Exec has its own quoting layer, followed by desktop-entry string escaping.
executable=$(printf '%s' "$package/Data/Desktop/install-desktop.sh" | sed 's/\\/\\\\/g; s/`/\\`/g; s/\$/\\$/g; s/"/\\"/g; s/%/%%/g; s/\\/\\\\/g')
icon=$(printf '%s' "$package/Data/Desktop/application.png" | sed 's/\\/\\\\/g')
entry=org.memoria.ff8.desktop

write_entry() (
    directory=$1
    mode=$2
    stage=$(mktemp -d "$directory/.memoria-desktop.XXXXXXXX") || exit 1
    trap 'rm -f -- "$stage/$entry"; rmdir -- "$stage"' EXIT
    trap 'exit 1' HUP INT TERM
    printf '%s\n' '[Desktop Entry]' 'Type=Application' 'Name=Memoria FF8' 'Comment=Play Final Fantasy VII and VIII with Memoria' "Exec=/bin/sh \"$executable\" --launch" "Icon=$icon" 'StartupWMClass=org.memoria.ff8' 'Terminal=false' 'Categories=Game;RolePlaying;' > "$stage/$entry" || exit 1
    chmod "$mode" "$stage/$entry" || exit 1
    # Moving into the parent replaces the file without following its symlink.
    mv -f -- "$stage/$entry" "$directory/"
)

mkdir -p -- "$applications"
CDPATH= cd -P -- "$applications"
applications=$PWD
if has_control_characters "$applications"; then
    printf '%s\n' 'The resolved applications directory must not contain control characters.' >&2
    exit 1
fi
destination=$applications/$entry
write_entry "$applications" 644
printf 'Installed %s\n' "$destination"

if command -v xdg-user-dir >/dev/null 2>&1; then
    if desktop=$(xdg-user-dir DESKTOP); then
        case "$desktop" in
            /*)
                if [ ! "$desktop" -ef "$HOME" ] && [ ! "$desktop" -ef "$applications" ]; then
                    if mkdir -p -- "$desktop" && write_entry "$desktop" 755; then
                        printf 'Installed %s\n' "$desktop/$entry"
                    else
                        printf '%s\n' 'Could not create the optional desktop shortcut. The applications menu entry is available.' >&2
                    fi
                fi
                ;;
        esac
    else
        printf '%s\n' 'Could not read the configured desktop directory. The applications menu entry is available.' >&2
    fi
fi

request_steam_shortcut() (
    if command -v holo-add-to-steam >/dev/null 2>&1; then
        helper=holo-add-to-steam
    elif command -v steamos-add-to-steam >/dev/null 2>&1; then
        helper=steamos-add-to-steam
    else
        if [ "$#" -ne 0 ]; then
            printf '%s\n' 'The SteamOS shortcut helper is unavailable. Add the launcher from Steam to continue.' >&2
        fi
        exit 0
    fi

    # Older SteamOS helpers interpolate this path into Python source.
    case "$destination" in
        *'\'*|*'"'*)
            printf '%s\n' 'The menu entry path cannot be passed safely to the SteamOS shortcut helper. Add the launcher from Steam to continue.' >&2
            exit 0
            ;;
    esac

    # Lock the directory so concurrent installers do not both submit. Steam may
    # keep running after the helper exits, so close the lock descriptor for it.
    flock -x 9 || exit 1
    marker=$applications/.org.memoria.ff8-steam-requested
    if [ "$#" -eq 0 ] && [ -d "$marker" ]; then
        exit 0
    fi
    # The helper can otherwise start a Steam client in the foreground.
    if ! pgrep -u "$(id -u)" -x steam >/dev/null; then
        printf '%s\n' 'Open Steam in Desktop Mode and run desktop registration again to request the shortcut.' >&2
        exit 0
    fi
    if "$helper" "$destination" 9<&-; then
        printf '%s\n' 'Requested the Memoria FF8 shortcut. Check the Non-Steam library in Steam.'
        if [ ! -d "$marker" ] && ! mkdir -- "$marker"; then
            printf '%s\n' 'Could not remember the Steam shortcut request. Another registration may request it again.' >&2
        fi
    else
        exit 1
    fi
) 9< "$applications"

if ! request_steam_shortcut "$@"; then
    printf '%s\n' 'Could not complete the Steam shortcut request. Run desktop registration again or add the launcher from Steam.' >&2
fi
