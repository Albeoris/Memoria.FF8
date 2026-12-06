#!/bin/sh
set -eu
channel=release

fail() {
    printf 'Memoria FF8: %s\n' "$*" >&2
    exit 1
}

# Read release JSON without requiring jq or Python. Selected strings are
# checked against their canonical spellings before use.
release_metadata() {
    LC_ALL=C awk -v document="$1" -v rid="$rid" -v channel="$channel" '
        function invalid() {
            exit 1
        }
        function whitespace() {
            while (substr(json, position, 1) ~ /[ \t\r\n]/) position++
        }
        function string(    offset, character, escape) {
            if (substr(json, position++, 1) != "\"") invalid()
            offset = position
            while (position <= length(json)) {
                character = substr(json, position++, 1)
                if (character == "\"") return substr(json, offset, position - offset - 1)
                if (character ~ /[[:cntrl:]]/) invalid()
                if (character != "\\") continue
                escape = substr(json, position++, 1)
                if (escape == "u") {
                    if (substr(json, position, 4) !~ /^[[:xdigit:]][[:xdigit:]][[:xdigit:]][[:xdigit:]]$/) invalid()
                    position += 4
                } else if (escape == "" || index("\"\\/bfnrt", escape) == 0) {
                    invalid()
                }
            }
            invalid()
        }
        function value(path, depth,    first, closing, count, key, separator, remainder) {
            if (depth > 32 || path in types) invalid()
            whitespace()
            first = substr(json, position, 1)
            if (first == "{" || first == "[") {
                closing = first == "{" ? "}" : "]"
                types[path] = first == "{" ? "object" : "array"
                position++
                whitespace()
                if (substr(json, position, 1) == closing) {
                    position++
                    return
                }
                do {
                    whitespace()
                    if (first == "{") {
                        key = string()
                        if (index(key, "\\") != 0) invalid()
                        whitespace()
                        if (substr(json, position++, 1) != ":") invalid()
                    } else {
                        key = ++count
                    }
                    value(path SUBSEP key, depth + 1)
                    whitespace()
                    separator = substr(json, position++, 1)
                } while (separator == ",")
                if (separator != closing) invalid()
            } else if (first == "\"") {
                types[path] = "string"
                fields[path] = string()
            } else {
                remainder = substr(json, position)
                if (match(remainder, /^-?(0|[1-9][0-9]*)(\.[0-9]+)?([Ee][+-]?[0-9]+)?/)) {
                    types[path] = "number"
                } else if (match(remainder, /^(true|false|null)/)) {
                    types[path] = "literal"
                } else {
                    invalid()
                }
                fields[path] = substr(remainder, 1, RLENGTH)
                position += RLENGTH
            }
        }
        function field(path, key, type,    name) {
            name = path SUBSEP key
            if (types[name] != type) invalid()
            return fields[name]
        }
        { json = json $0 "\n" }
        END {
            root = "$"
            position = 1
            value(root, 0)
            whitespace()
            if (position <= length(json) || field(root, "schemaVersion", "number") !~ /^2$/) invalid()
            if (document == "pointer") {
                release = root SUBSEP "channels" SUBSEP channel
                tag = field(release, "tag", "string")
                build = field(release, "buildId", "string")
                url = field(release, "manifestUrl", "string")
                digest = field(release, "sha256", "string")
                if (channel == "nightly") {
                    if (tag != "nightly") invalid()
                } else if (channel != "release" || (tag != "v0.10.3" && tag !~ /^v[1-9][0-9]*\.[0-9]+\.[0-9]+(\.[0-9]+)?$/)) {
                    invalid()
                }
                if (length(build) != 40 || build !~ /^[0-9a-f]+$/ || length(digest) != 64 || digest !~ /^[0-9a-f]+$/) invalid()
                printf "%s\t%s\t%s\t%s\n", tag, build, url, digest
            } else {
                artifacts = root SUBSEP "artifacts"
                if (types[artifacts] != "array") invalid()
                for (i = 1; (artifacts SUBSEP i) in types; i++) {
                    slot = artifacts SUBSEP i
                    if (!((slot SUBSEP "rid") in types)) continue
                    if (field(slot, "rid", "string") != rid) continue
                    if (selected != "") invalid()
                    selected = slot
                }
                if (selected == "") invalid()
                tag = field(root, "tag", "string")
                build = field(root, "source", "string")
                protocol = field(root, "minBootstrapProtocol", "number")
                name = field(selected, "name", "string")
                url = field(selected, "url", "string")
                size = field(selected, "size", "number")
                digest = field(selected, "sha256", "string")
                updater = field(selected, "updater", "string")
                if (size !~ /^[1-9][0-9]*$/ || length(digest) != 64 || digest !~ /^[0-9a-f]+$/) invalid()
                printf "%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n", tag, build, protocol, name, url, size, digest, updater
            }
        }
    ' "$2"
}

fetch() {
    curl --disable -fsSL --proto '=https' --proto-redir '=https' --retry 2 --max-filesize "$3" --output "$2" "$1"
}

verify_digest() {
    if [ "$platform" = Linux ]; then
        checksum=$(sha256sum < "$1") || return 1
    else
        checksum=$(shasum -a 256 < "$1") || return 1
    fi
    [ "${checksum%% *}" = "$2" ]
}

platform=$(uname -s)
arch=$(uname -m)
home=$(CDPATH= cd -P -- "${HOME:?HOME must name a writable home directory}" && pwd -P) || fail 'Could not resolve the home directory.'
case "$platform" in
    Linux)
        [ "$arch" = x86_64 ] || fail "The Linux package requires x64 hardware (found $arch)."
        rid=linux-x64
        parent="$home/Games"
        name=Memoria-FF8
        ;;
    Darwin)
        version=$(sw_vers -productVersion)
        [ "${version%%.*}" -ge 26 ] || fail "The Mac package requires macOS 26 or later (found $version)."
        # A terminal running under Rosetta reports x86_64 on Apple Silicon.
        if [ "$arch" = x86_64 ] && [ "$(sysctl -n hw.optional.arm64 2>/dev/null || :)" = 1 ]; then
            arch=arm64
        fi
        case "$arch" in
            arm64) rid=osx-arm64 ;;
            x86_64) rid=osx-x64 ;;
            *) fail "Unsupported Mac architecture: $arch." ;;
        esac
        parent="$home/Applications"
        name=Memoria.FF8.app
        ;;
    *) fail "This installer supports Linux and macOS (found $platform)." ;;
esac

destination="$parent/$name"
[ ! -L "$parent" ] && [ ! -L "$destination" ] || fail "Install paths must not be symbolic links: $destination."
[ ! -e "$destination" ] || [ -d "$destination" ] || fail "Another file already exists at $destination."
mkdir -p -- "$parent" || fail "Could not create $parent."
[ "$(CDPATH= cd -P -- "$parent" && pwd -P)" = "$parent" ] || fail "The installation parent is outside the expected path: $parent."
[ -w "$parent" ] || fail "The installation parent is not writable: $parent."

umask 077
stage=$(mktemp -d "$parent/.memoria-install.XXXXXXXX") || fail 'Could not create a private installation staging directory.'
trap 'rm -rf -- "$stage"' 0
trap 'exit 1' HUP INT TERM

repo=https://github.com/Albeoris/Memoria.FF8
metadata_limit=1048576
tab=$(printf '\t')
pointer="$stage/updates-v2.json"
manifest="$stage/release-artifacts.json"
fetch "$repo/releases/latest/download/updates-v2.json" "$pointer" "$metadata_limit" || fail 'Could not download the update channel information.'
pointer_fields=$(release_metadata pointer "$pointer") || fail "The update pointer has no valid $channel entry."
IFS="$tab" read -r tag build_id manifest_url manifest_digest <<EOF
$pointer_fields
EOF
release_path="$repo/releases/download/$tag"
[ "$manifest_url" = "$release_path/release-artifacts.json" ] || fail "The manifest URL does not match $tag."
fetch "$manifest_url" "$manifest" "$metadata_limit" || fail 'Could not download the release manifest.'
verify_digest "$manifest" "$manifest_digest" || fail 'The release manifest failed SHA-256 verification.'
release_fields=$(release_metadata manifest "$manifest") || fail "The release manifest has no valid artifact for $rid."
IFS="$tab" read -r manifest_tag manifest_build protocol archive archive_url archive_size archive_digest updater <<EOF
$release_fields
EOF
[ "$manifest_tag" = "$tag" ] && [ "$manifest_build" = "$build_id" ] || fail 'The release manifest and release pointer describe different builds.'
[ "$protocol" = 2 ] || fail 'This release needs a different installer protocol.'
case "$archive" in
    ''|*[!A-Za-z0-9._-]*) fail 'The release archive name must be a plain filename.' ;;
    *.tar.gz) [ "$channel:$tag" = release:v0.10.3 ] || fail "Unexpected legacy archive for $tag." ;;
    *.zip) command -v unzip >/dev/null 2>&1 || fail 'Install unzip to extract the release ZIP.' ;;
    *) fail "Unsupported archive format for $rid." ;;
esac
case "$updater" in
    ''|/*|*/|*//*|*\\*|*:*|.|..|./*|../*|*/./*|*/../*|*/.|*/..) fail 'The updater path is not a safe relative file path.' ;;
esac
[ "$archive_url" = "$release_path/$archive" ] || fail "The archive URL does not match $tag."

payload="$stage/payload"
archive_file="$stage/$archive"
printf 'Downloading %s (%s)…\n' "$archive" "$tag"
fetch "$archive_url" "$archive_file" "$archive_size" || fail 'Could not download the release archive.'
bytes=$(wc -c < "$archive_file" | tr -d '[:space:]')
[ "$bytes" = "$archive_size" ] || fail 'The downloaded archive size does not match the release manifest.'
verify_digest "$archive_file" "$archive_digest" || fail 'The downloaded archive failed SHA-256 verification.'

# Validate every archive name and entry type before extraction.
unset TAR_OPTIONS UNZIP UNZIPOPT ZIPINFO ZIPINFOOPT
paths="$stage/archive-paths"
modes="$stage/archive-modes"
case "$archive" in
    *.tar.gz)
        tar -tzf "$archive_file" > "$paths" && tar -tvzf "$archive_file" > "$modes" || fail 'Could not read the tar archive.'
        ;;
    *.zip)
        unzip -Z -1 "$archive_file" > "$paths" && unzip -Z -l "$archive_file" > "$modes" || fail 'Could not read the ZIP archive.'
        ;;
esac
LC_ALL=C awk -v updater="$updater" '
    {
        path = $0
        sub(/^\.\//, "", path)
        if (path == "" && $0 == "./") next
        sub(/\/$/, "", path)
        if (path == "" || path ~ /[[:cntrl:]\\:]/ || path ~ /(^|\/)(\.|\.\.)(\/|$)/ || path ~ /(^\/|\/\/)/ || seen[tolower(path)]++) exit 1
        if (path == updater) found = 1
    }
    END { if (!found) exit 1 }
' "$paths" || fail 'The archive has unsafe paths or is missing its updater.'
LC_ALL=C awk -v updater="$updater" '
    FNR == NR {
        paths[++count] = $0
        next
    }
    length($1) == 10 && $1 ~ /^[-bcdhlps?][rwxStTs?-]+$/ {
        path = paths[++entries]
        sub(/^\.\//, "", path)
        if ($1 !~ /^[-d][rwx-]+$/) exit 1
        if (path == updater) {
            if (substr($1, 1, 1) != "-" || substr($1, 4, 1) != "x") exit 1
            found = 1
        }
    }
    END { if (entries != count || !found) exit 1 }
' "$paths" "$modes" || fail 'The archive has unsupported entry types or its updater is not executable.'

mkdir -- "$payload"
# The staging directory is private. Preserve the package permissions inside it.
case "$archive" in
    *.tar.gz) (umask 022; tar -xzf "$archive_file" --no-same-owner -C "$payload") || fail 'Could not extract the tar archive.' ;;
    *.zip) (umask 022; unzip -q -n "$archive_file" -d "$payload") || fail 'Could not extract the ZIP archive.' ;;
esac
special=$(find "$payload" ! -type f ! -type d -print) || fail 'Could not verify the extracted package.'
[ -z "$special" ] || fail 'The extracted package contains a symbolic link or another unsupported entry.'
[ -f "$payload/$updater" ] && [ -x "$payload/$updater" ] || fail 'The verified package is missing its executable updater.'
if [ "$platform" = Darwin ]; then
    signed="$payload/$updater"
    enclosing=${signed%/*}
    while [ "$enclosing" != "$payload" ]; do
        case "$enclosing" in
            *.app) signed=$enclosing; break ;;
        esac
        enclosing=${enclosing%/*}
    done
    codesign --verify --deep --strict "$signed" || fail 'The downloaded Mac updater failed signature verification.'
fi

[ ! -L "$destination" ] || fail "The install path became a symbolic link: $destination."
"$payload/$updater" --install-update-v2 "$destination" "$rid" "$build_id" --launch "$@"
