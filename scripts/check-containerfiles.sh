#!/usr/bin/env bash
# Static check of the Containerfiles. It reads the files and never builds, runs or pulls an image, so it is safe on the work
# laptop; the images themselves are proved by scripts/smoke-containers.sh (CI or the Mac).
# Usage: check-containerfiles.sh [Containerfile ...]     (no argument: the five real ones)
# The component is the name of the folder that holds the file (GameApi, SessionStore, Hint, model, collector).
# Instruction words (FROM, AS, USER, HEALTHCHECK) are read in any case, because Docker accepts lower case.
# Rules (each failure prints "FAIL <file>: rule=<name>: <why>"):
#   file-missing                          the file must exist (a missing file is never skipped)
#   base-not-pinned-by-digest             every base image must be image@sha256:<64 hex>, so one pin covers both platforms
#   base-digest-invalid                   a digest that is not 64 hex characters
#   user-missing / user-is-root / user-not-numeric
#                                         the last stage must end as a numeric non-root user ($APP_UID is the .NET image's
#                                         numeric id); Kubernetes cannot prove a user NAME is not root
#   healthcheck-missing / healthcheck-path
#                                         the last stage has a HEALTHCHECK on the path the plan names for that component
#   model-default-mode                    the model image must not default HINT_MODE to anything but success (the server.mjs default)
#   game-api-has-supplied-store-settings  game-api has no database any more, so STORE and GAME_DB must not be in its file
# A placeholder (the word TBD in a base image) is not a failure and not a pass: it is PENDING until the network can give the
# real tag and digest. Exit codes: 0 all rules hold; 1 a rule is broken; 3 nothing is broken but something is PENDING.
set -eu
cd "$(dirname "$0")/.."

fails=0
pendings=0

fail() {
  echo "FAIL $1: rule=$2: $3"
  fails=$((fails + 1))
}

pending() {
  echo "PENDING $1: rule=$2: $3"
  pendings=$((pendings + 1))
}

# The HEALTHCHECK path the plan (section 7) names for each component.
expected_health_path() {
  case "$1" in
    GameApi | SessionStore | Hint) echo "/health" ;;
    model | collector) echo "/healthz" ;;
    *) echo "" ;;
  esac
}

# Rule base-*: every FROM line that is not an earlier build stage and not scratch.
check_bases() {
  local file="$1" text="$2" line image words next_word stage_names=" "
  while IFS= read -r line; do
    read -ra words <<<"$line"
    local index=1
    while [[ "${words[$index]:-}" == --* ]]; do index=$((index + 1)); done
    image="${words[$index]:-}"
    local next=$((index + 1))
    local stage_name=""
    next_word="${words[$next]:-}"
    if [[ "$next_word" == [aA][sS] ]]; then
      stage_name="${words[$((next + 1))]:-}"
    fi
    if [ "$image" != "scratch" ] && [[ "$stage_names" != *" $image "* ]]; then
      if [[ "$image" == *TBD* ]]; then
        pending "$file" "base-placeholder" "$image has a placeholder; the real tag and digest need the network"
      elif [[ "$image" != *@sha256:* ]]; then
        fail "$file" "base-not-pinned-by-digest" "$image has no @sha256: digest"
      elif ! [[ "${image##*@sha256:}" =~ ^[0-9a-f]{64}$ ]]; then
        fail "$file" "base-digest-invalid" "$image: the digest is not 64 lowercase hex characters"
      fi
    fi
    if [ -n "$stage_name" ]; then
      stage_names="$stage_names$stage_name "
    fi
  done < <(grep -Ei '^FROM ' <<<"$text")
}

# Rule user-*: the last USER of the last stage.
check_user() {
  local file="$1" text="$2" user
  user="$(awk 'tolower($1)=="from"{user=""} tolower($1)=="user"{user=$2} END{print user}' <<<"$text")"
  if [ -z "$user" ]; then
    fail "$file" "user-missing" "the last stage never sets USER, so it would run as root"
  elif [[ "$user" == "0" || "$user" == 0:* || "$user" == "root" || "$user" == root:* ]]; then
    fail "$file" "user-is-root" "USER $user"
  elif ! [[ "$user" =~ ^[1-9][0-9]*(:[0-9]+)?$ || "$user" == '$APP_UID' || "$user" == '${APP_UID}' ]]; then
    fail "$file" "user-not-numeric" "USER $user is a name; use a numeric id"
  fi
}

# Rule healthcheck-*: a HEALTHCHECK in the last stage that names the right path.
check_healthcheck() {
  local file="$1" text="$2" component="$3" health wanted
  health="$(awk 'tolower($1)=="from"{hc=""} tolower($1)=="healthcheck"{hc=$0} END{print hc}' <<<"$text")"
  wanted="$(expected_health_path "$component")"
  if [ -z "$health" ]; then
    fail "$file" "healthcheck-missing" "the last stage has no HEALTHCHECK"
  elif [ -z "$wanted" ]; then
    fail "$file" "unknown-component" "the folder name $component is not one of GameApi, SessionStore, Hint, model, collector"
  elif ! grep -Eq "${wanted}([^A-Za-z0-9]|\$)" <<<"$health"; then
    fail "$file" "healthcheck-path" "the HEALTHCHECK does not call $wanted"
  fi
}

# Rule game-api-has-supplied-store-settings.
check_game_api_has_no_database() {
  local file="$1" text="$2"
  if grep -Eq '(^|[[:space:]])(STORE|GAME_DB)=|^ENV[[:space:]]+(STORE|GAME_DB)[[:space:]]' <<<"$text"; then
    fail "$file" "game-api-has-supplied-store-settings" "STORE or GAME_DB is set; the sessions live in session-store"
  fi
}

# Rule model-default-mode: the pod environment sets any other mode; an image default of timeout would silently break hints.
check_model_default_mode() {
  local file="$1" text="$2"
  if grep -Eq 'HINT_MODE=(timeout|validation)' <<<"$text"; then
    fail "$file" "model-default-mode" "HINT_MODE is set to something other than success; the image default must match server.mjs"
  fi
}

check_file() {
  local file="$1" component text
  component="$(basename "$(dirname "$file")")"
  if [ ! -f "$file" ]; then
    fail "$file" "file-missing" "the Containerfile does not exist"
    return
  fi
  # One instruction per line: lines ending in a backslash are joined, comment lines are dropped.
  text="$(sed -e ':a' -e '/\\$/N; s/\\\n//; ta' "$file" | grep -v '^[[:space:]]*#')"
  check_bases "$file" "$text"
  check_user "$file" "$text"
  check_healthcheck "$file" "$text" "$component"
  if [ "$component" = "model" ]; then
    check_model_default_mode "$file" "$text"
  fi
  if [ "$component" = "GameApi" ]; then
    check_game_api_has_no_database "$file" "$text"
  fi
}

if [ "$#" -eq 0 ]; then
  set -- src/GameApi/Containerfile src/SessionStore/Containerfile src/Hint/Containerfile model/Containerfile collector/Containerfile
fi

for file in "$@"; do
  check_file "$file"
done

if [ "$fails" -gt 0 ]; then
  echo "FAIL: $fails rule(s) broken"
  exit 1
fi
if [ "$pendings" -gt 0 ]; then
  echo "PENDING: no rule is broken, $pendings placeholder(s) wait for the network (exit 3 is not a pass)"
  exit 3
fi
echo "PASS: every Containerfile rule holds"
exit 0
