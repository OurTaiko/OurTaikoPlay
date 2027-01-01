#!/bin/bash
# The real servers world mode needs, on this machine and apart from everything else on it: the site (OurTaikoNet)
# and its world service, the account center (OurTaikoSSO), databases of their own in the local PostgreSQL
# (ourtaiko_e2e_net, ourtaiko_e2e_sso), loopback ports only. WorldSiteLiveTests is played against it.
#
#   stack.sh setup              makes all of it anew (the old databases are dropped), with three accounts and two songs
#   stack.sh start|stop WHAT…   sso, site, world
#   stack.sh build              newer servers from the two repositories; the databases stay
#   stack.sh sim PLAYERS SECS   players of tools/world-sim in the hall; stop sim
#   stack.sh scores             the newest scores on the site, a JSON object a line
#   stack.sh env                the variables of WorldSiteLiveTests, to eval
#   stack.sh remove             stops everything, and drops the databases and the files
#
# NET_REPO and SSO_REPO are the two repositories (their committed HEAD is used; beside this one by default),
# TJAPARSER_BIN is OurTaikoNet's chart parser, SSO_PYTHON a Python with OurTaikoSSO's requirements, and
# WORLD_E2E_DIR where everything is kept. ffmpeg (with libvorbis), Go and psql have to be there.
set -euo pipefail
umask 077
here=$(cd "$(dirname "$0")" && pwd)
repos=$(cd "$here/../../.." && pwd)
NET_REPO=${NET_REPO:-$repos/OurTaikoNet} SSO_REPO=${SSO_REPO:-$repos/OurTaikoSSO}
SSO_PYTHON=${SSO_PYTHON:-$SSO_REPO/.venv/bin/python}
dir=${WORLD_E2E_DIR:-$here/../../Library/world-e2e}
mkdir -p "$dir"/{bin,log,pid,store,songs}
dir=$(cd "$dir" && pwd)
sso=http://127.0.0.1:18090 site=http://127.0.0.1:18091 world=127.0.0.1:18064 internal=127.0.0.1:18065 admin=127.0.0.1:18087
export PYTHONDONTWRITEBYTECODE=1

stop() {
  local file=$dir/pid/$1 pid
  [ -f "$file" ] || return 0
  pid=$(cat "$file")
  kill "$pid" 2>/dev/null || true
  for _ in $(seq 100); do kill -0 "$pid" 2>/dev/null || break; sleep .1; done
  rm -f "$file"
}

run() {
  local name=$1; shift
  "$@" >>"$dir/log/$name.log" 2>&1 </dev/null &
  echo $! >"$dir/pid/$name"
  disown
}

answers() { for _ in $(seq 200); do curl -s -o /dev/null -m 1 "$1" && return 0; sleep .1; done; echo "$1 does not answer" >&2; return 1; }

site_env() {
  export DATABASE_URL='postgres:///ourtaiko_e2e_net?host=/tmp&sslmode=disable' LISTEN_ADDR=${site#http://} APP_ORIGIN=$site STORAGE_DIR=$dir/store
  export WORLD_INTERNAL_ADDR=$internal WORLD_PUBLIC_URL=http://$world WORLD_ADMIN_URL=http://$admin
  : "${TJAPARSER_BIN:?names the chart parser of OurTaikoNet}"
  export TJAPARSER_BIN
}

# In a shell of its own, so that a server's environment stays its own.
start() (
  stop "$1"
  case $1 in
    sso) cd "$dir/sso"; run sso "$SSO_PYTHON" manage.py runserver --noreload "${sso#http://}"; answers $sso/healthz ;;
    site)
      site_env
      export SSO_ISSUER=$sso SSO_SERVICE_ID=e2e-site SSO_CLIENT_ID=e2e-site SSO_REDIRECT_URL=$site/api/v2/auth/sso/callback
      SSO_SERVICE_KEY=$(cat "$dir/service.key") SSO_CLIENT_SECRET=$(cat "$dir/service.key") SESSION_ENCRYPTION_KEY=$(cat "$dir/session.key")
      export SSO_SERVICE_KEY SSO_CLIENT_SECRET SESSION_ENCRYPTION_KEY
      run site "$dir/bin/server"; answers $site/healthz ;;
    # The site without an account center, where the songs are uploaded.
    dev-site) site_env; export DEV_USER_ID=de000000000000000000000000000001; run dev-site "$dir/bin/server"; answers $site/healthz ;;
    world)
      export WORLD_LISTEN_ADDR=$world WORLD_ADMIN_ADDR=$admin WORLD_SITE_INTERNAL_URL=http://$internal
      WORLD_DEV_PLAYERS=$(for i in $(seq 40); do printf 'd%031x,' "$i"; done)
      export WORLD_DEV_PLAYERS=${WORLD_DEV_PLAYERS%,}
      run world "$dir/bin/world"; answers http://$admin/healthz ;;
    *) echo "There is no $1" >&2; return 2 ;;
  esac
)

build() {
  rm -rf "$dir/net"; mkdir "$dir/net"
  git -C "$NET_REPO" archive HEAD | tar -x -C "$dir/net"
  (cd "$dir/net" && for name in cmd/server cmd/world tools/world-sim; do go build -o "$dir/bin/$(basename $name)" ./$name; done)
}

upload() {
  local token name
  curl -s -c "$dir/cookies" -L -o /dev/null "$site/api/v2/auth/sso/login?next=/"
  token=$(curl -s -b "$dir/cookies" $site/api/v2/me | python3 -I -c 'import json, sys; print(json.load(sys.stdin)["csrfToken"])')
  for name in e2e-long e2e-short; do
    curl -s -f -b "$dir/cookies" -H "Origin: $site" -H "X-CSRF-Token: $token" -H "Idempotency-Key: $(uuidgen)" \
      -F "tja=@$dir/songs/$name.tja" -F "audio=@$dir/songs/$name.ogg" $site/api/v2/sources/fanmade/charts >/dev/null
  done
  rm "$dir/cookies"
  # The site takes its time over an upload.
  for _ in $(seq 60); do
    songs=$(psql -h /tmp -At ourtaiko_e2e_net -c "SELECT string_agg(id, ',' ORDER BY title) FROM fanmade.charts WHERE title IN ('E2E Long Way', 'E2E Short Run') HAVING count(*) = 2")
    [ -n "$songs" ] && { printf %s "$songs" >"$dir/songs.ids"; return 0; }
    sleep .5
  done
  echo "The songs did not get onto the site" >&2; return 1
}

setup() {
  for name in sim world site dev-site sso; do stop $name; done
  build
  rm -rf "$dir/sso"; mkdir "$dir/sso"
  git -C "$SSO_REPO" archive HEAD | tar -x -C "$dir/sso"
  for name in ourtaiko_e2e_net ourtaiko_e2e_sso; do dropdb -h /tmp --if-exists $name; createdb -h /tmp $name; done
  openssl rand -hex 32 >"$dir/service.key"; openssl rand -hex 32 >"$dir/session.key"
  (
    cd "$dir/sso"
    "$SSO_PYTHON" scripts/setup_dev.py >/dev/null
    sed -i.old -e 's#^DATABASE_URL=.*#DATABASE_URL=postgres://localhost/ourtaiko_e2e_sso?host=/tmp\&sslmode=disable#' -e "s#^SSO_BASE_URL=.*#SSO_BASE_URL=$sso#" .env
    "$SSO_PYTHON" manage.py migrate --verbosity 0
    "$SSO_PYTHON" manage.py shell -c "
import json
from oauth2_provider.models import Application
from accounts.game_accounts import game_client, issue_account
from accounts.models import ApplicationAccess, User
app = Application.objects.create(client_id='e2e-site', name='World e2e', client_secret=open('$dir/service.key').read().strip(),
    client_type='confidential', authorization_grant_type='authorization-code', algorithm='RS256', redirect_uris='$site/api/v2/auth/sso/callback')
ApplicationAccess.objects.create(application=app)
made = []
for name, nickname in (('e2eDon', 'どんE2E'), ('e2eKatsu', 'かつE2E'), ('e2eThird', 'さんE2E')):
    user = User.objects.create_user(username=name, nickname=nickname, email=name.lower() + '@example.test', email_verified=True)
    # What the game is given once a player confirmed it in their browser.
    signed_in = json.loads(issue_account(user, game_client(), 'world-e2e').content)
    made.append({'token': signed_in['token'], 'userId': user.pk, 'username': name, 'nickname': nickname})
open('$dir/accounts.json', 'w').write(json.dumps(made))
"
  )
  python3 -I "$here/songs.py" "$dir/songs"
  (site_env; DEV_USER_ID=de000000000000000000000000000001 "$dir/bin/server" -init)
  start dev-site; upload; stop dev-site
}

case ${1:-} in
  setup | build) "$1" ;;
  start | stop) what=$1; shift; for name in "$@"; do "$what" "$name"; done ;;
  sim) stop sim; run sim "$dir/bin/world-sim" -addr $world -song "fanmade/$(cut -d, -f2 "$dir/songs.ids")" -players "$2" -for "$3s" -length 24s ;;
  scores)
    psql -h /tmp -At ourtaiko_e2e_net -c "SELECT json_build_object('id', id, 'user_id', user_id, 'good', good, 'ok', ok, 'bad', bad, 'score', score, 'max_combo', max_combo,
      'drumroll', drumroll, 'match_id', match_id, 'match_seat', match_seat, 'match_remote', match_remote, 'inputs', jsonb_array_length(replay_data->'inputs'))
      FROM net.scores ORDER BY submitted_at DESC LIMIT 20" ;;
  env)
    printf 'export OURTAIKO_E2E_SITE=%s OURTAIKO_E2E_CENTER=%s OURTAIKO_E2E_ACCOUNTS=%q OURTAIKO_E2E_SONGS=%s OURTAIKO_E2E_STACK=%q\n' \
      $site $sso "$dir/accounts.json" "$(cat "$dir/songs.ids")" "$here/stack.sh" ;;
  remove)
    for name in sim world site dev-site sso; do stop $name; done
    dropdb -h /tmp --if-exists ourtaiko_e2e_net; dropdb -h /tmp --if-exists ourtaiko_e2e_sso
    rm -rf "$dir" ;;
  *) sed -n '2,/^set/p' "$0" | sed '$d;s/^# \{0,1\}//'; exit 2 ;;
esac
