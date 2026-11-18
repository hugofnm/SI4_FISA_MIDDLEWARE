#!/usr/bin/env bash
# Lance tout PolyMiam en local :
#   Docker      ActiveMQ + PostgreSQL (Polyveroo), Keycloak, et la base du COO si COO_STOCKAGE=postgres
#   Services    les 6 services SOAP de Polyveroo (PS7), le service de commande du COO, le front, la passerelle
#
#   ./gateway/lancer-tout.sh           démarre tout ; Ctrl+C arrête les services (les conteneurs restent lancés)
#   ./gateway/lancer-tout.sh arreter   arrête aussi les conteneurs Docker
#
# Réglages (variables d'environnement, toutes facultatives) :
#   COO_DIR            dépôt du COO (défaut : coo-si4-26-27-coo-steats-group-2 à côté de ce dépôt)
#   COO_STOCKAGE       memory (défaut, données de démo rechargées à chaque lancement) ou postgres
#   PASSERELLE_PORT    port de la passerelle (défaut 8080)
#   POLYVEROO_DB_PORT  port du PostgreSQL de Polyveroo (défaut 5432, ou 5433 si 5432 est déjà pris)
#
# Les mots de passe locaux (admin Keycloak, comptes de test) sont créés au premier lancement dans gateway/.env,
# qui est ignoré par git.
set -euo pipefail

RACINE=$(cd "$(dirname "$0")/.." && pwd)
GATEWAY="$RACINE/gateway"
LOGS="$GATEWAY/logs"
COO_DIR=${COO_DIR:-"$(dirname "$RACINE")/coo-si4-26-27-coo-steats-group-2"}
COO_STOCKAGE=${COO_STOCKAGE:-memory}
COO_PORT=8082
FRONT_PORT=8083
PASSERELLE_PORT=${PASSERELLE_PORT:-8080}
PORTS_PS7="5001 5002 5003 5004 5034 5081"

info() { printf '\033[1;32m==>\033[0m %s\n' "$*"; }
attention() { printf '\033[1;33m !\033[0m %s\n' "$*" >&2; }
erreur() {
    printf '\033[1;31mErreur :\033[0m %s\n' "$*" >&2
    exit 1
}

# dotnet installé dans ~/.dotnet sans être dans le PATH
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
    export PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

port_occupe() { (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null; }

qui_ecoute() {
    if command -v lsof >/dev/null 2>&1; then
        lsof -nP -iTCP:"$1" -sTCP:LISTEN 2>/dev/null | awk 'NR == 2 { print $1 " (pid " $2 ")" }'
    fi
}

compose_polyveroo() { docker compose -f "$RACINE/Polyveroo/compose.yaml" "$@"; }
compose_keycloak() { docker compose -f "$GATEWAY/compose.yaml" "$@"; }
compose_coo() { docker compose -f "$COO_DIR/docker-compose.yml" "$@"; }

# mots de passe locaux : créés une fois, puis relus à chaque lancement
charger_env() {
    if [ ! -f "$GATEWAY/.env" ]; then
        info "Création de gateway/.env (mots de passe locaux, ignoré par git)"
        (
            umask 077
            echo "KC_ADMIN_PASSWORD=$(openssl rand -hex 12)"
            echo "POLYMIAM_TEST_PASSWORD=$(openssl rand -hex 8)"
        ) > "$GATEWAY/.env"
    fi
    set -a
    # shellcheck disable=SC1091
    . "$GATEWAY/.env"
    set +a
    : "${KC_ADMIN_PASSWORD:?KC_ADMIN_PASSWORD manque dans gateway/.env}"
    : "${POLYMIAM_TEST_PASSWORD:?POLYMIAM_TEST_PASSWORD manque dans gateway/.env}"
}

# ---------- arreter : les conteneurs Docker ----------

if [ "${1:-}" = "arreter" ]; then
    charger_env
    info "Arrêt de Keycloak"
    compose_keycloak stop
    info "Arrêt d'ActiveMQ et du PostgreSQL de Polyveroo"
    compose_polyveroo stop
    if [ "$COO_STOCKAGE" = postgres ] && [ -f "$COO_DIR/docker-compose.yml" ]; then
        info "Arrêt du PostgreSQL du COO"
        compose_coo stop
    fi
    exit 0
fi

# ---------- vérifications ----------

command -v docker >/dev/null 2>&1 || erreur "Docker est introuvable."
docker info >/dev/null 2>&1 || erreur "Docker ne répond pas : lance Docker Desktop puis relance ce script."
command -v dotnet >/dev/null 2>&1 || erreur "dotnet (SDK .NET 10) est introuvable."
command -v curl >/dev/null 2>&1 || erreur "curl est introuvable."
command -v openssl >/dev/null 2>&1 || erreur "openssl est introuvable."

LANCER_COO=1
if [ ! -f "$COO_DIR/pom.xml" ]; then
    LANCER_COO=0
    attention "Dépôt du COO introuvable ($COO_DIR) : le site n'aura ni restaurants ni commandes."
    attention "Indique son dossier avec COO_DIR=/chemin/vers/le/depot ./gateway/lancer-tout.sh"
elif ! command -v mvn >/dev/null 2>&1; then
    erreur "Maven (mvn) est introuvable : il faut Java et Maven pour lancer le service de commande du COO."
fi
case "$COO_STOCKAGE" in
    memory | postgres) ;;
    *) erreur "COO_STOCKAGE doit valoir memory ou postgres (valeur actuelle : $COO_STOCKAGE)." ;;
esac

# ports des services lancés par ce script (ceux de Docker sont gérés plus bas)
PORTS="$PASSERELLE_PORT $FRONT_PORT $PORTS_PS7"
[ "$LANCER_COO" = 1 ] && PORTS="$PORTS $COO_PORT"
OCCUPES=""
for port in $PORTS; do
    if port_occupe "$port"; then
        OCCUPES="$OCCUPES\n  - $port : $(qui_ecoute "$port")"
    fi
done
if [ -n "$OCCUPES" ]; then
    printf '\033[1;31mErreur :\033[0m ces ports sont déjà pris :%b\n' "$OCCUPES" >&2
    if port_occupe "$PASSERELLE_PORT"; then
        echo "Sur $PASSERELLE_PORT, c'est souvent l'ancienne passerelle du COO (ApiGatewayServer) : arrête-la," >&2
        echo "ou lance la nôtre ailleurs : PASSERELLE_PORT=8090 ./gateway/lancer-tout.sh" >&2
    fi
    echo "Arrête ces programmes (ou un lancement précédent de ce script) puis relance." >&2
    exit 1
fi

mkdir -p "$LOGS"
charger_env

# ---------- Docker ----------

if [ "$LANCER_COO" = 1 ] && [ "$COO_STOCKAGE" = postgres ]; then
    info "PostgreSQL du COO"
    compose_coo up -d
fi

# la base du COO et celle de Polyveroo veulent toutes les deux 5432
if [ -z "${POLYVEROO_DB_PORT:-}" ]; then
    if [ -n "$(compose_polyveroo ps -q --status running postgres 2>/dev/null)" ]; then
        POLYVEROO_DB_PORT=$(compose_polyveroo port postgres 5432 | sed 's/.*://')
    elif port_occupe 5432; then
        POLYVEROO_DB_PORT=5433
        attention "5432 est pris par $(qui_ecoute 5432) : le PostgreSQL de Polyveroo sera sur 5433."
    else
        POLYVEROO_DB_PORT=5432
    fi
fi
export POLYVEROO_DB_PORT

info "ActiveMQ et PostgreSQL de Polyveroo (port $POLYVEROO_DB_PORT)"
compose_polyveroo up -d

info "Keycloak (port 8180)"
compose_keycloak up -d

info "Attente de Keycloak (jusqu'à 3 min au premier lancement)…"
essais=0
until curl -sf -o /dev/null http://localhost:8180/realms/polymiam/.well-known/openid-configuration; do
    essais=$((essais + 1))
    [ "$essais" -ge 180 ] && erreur "Keycloak ne démarre pas : docker compose -f gateway/compose.yaml logs keycloak"
    sleep 1
done

info "Comptes de test et secret du client Keycloak"
if ! PASSERELLE_PORT="$PASSERELLE_PORT" "$GATEWAY/keycloak/init-comptes.sh" > "$LOGS/keycloak-init.log" 2>&1; then
    cat "$LOGS/keycloak-init.log" >&2
    erreur "L'initialisation de Keycloak a échoué. Si le mot de passe admin de gateway/.env a changé depuis la création
du conteneur, repars de zéro avec : docker compose -f gateway/compose.yaml down -v"
fi

# ---------- compilation ----------
# une seule compilation avant de tout lancer : la SharedLibrary est partagée par PS7 et la passerelle

info "Compilation des projets .NET (journal : gateway/logs/build.log)"
{
    dotnet build "$RACINE/Polyveroo/Polyveroo.slnx" -v q
    dotnet build "$RACINE/front-end/Front.slnx" -v q
    dotnet build "$GATEWAY/Gateway/Gateway.csproj" -v q
} > "$LOGS/build.log" 2>&1 || erreur "La compilation a échoué, voir gateway/logs/build.log"

# ---------- services ----------

# chaque service dans son propre groupe de processus, pour tout arrêter d'un coup avec Ctrl+C
set -m
PIDS=""

lancer() {
    local nom=$1 dossier=$2
    shift 2
    (cd "$dossier" && exec "$@") < /dev/null > "$LOGS/$nom.log" 2>&1 &
    PIDS="$PIDS $!"
    eval "PID_$nom=$!"
}

arreter_services() {
    trap - INT TERM EXIT
    echo
    info "Arrêt des services…"
    for pid in $PIDS; do
        kill -TERM -- "-$pid" 2>/dev/null || true
    done
    sleep 3
    for pid in $PIDS; do
        kill -KILL -- "-$pid" 2>/dev/null || true
    done
    info "Services arrêtés. Docker tourne encore : ./gateway/lancer-tout.sh arreter pour l'arrêter aussi."
}
trap arreter_services INT TERM EXIT

# attend qu'un service réponde ; s'il s'arrête avant, on montre la fin de son journal
attendre() {
    local nom=$1 port=$2 limite=$3 essais=0 pid
    eval "pid=\$PID_$nom"
    until port_occupe "$port"; do
        if ! kill -0 "$pid" 2>/dev/null; then
            attention "$nom s'est arrêté, fin de gateway/logs/$nom.log :"
            tail -n 15 "$LOGS/$nom.log" >&2
            return 1
        fi
        essais=$((essais + 1))
        if [ "$essais" -ge "$limite" ]; then
            attention "$nom ne répond toujours pas sur le port $port, voir gateway/logs/$nom.log"
            return 1
        fi
        sleep 1
    done
}

DB="Host=localhost;Port=$POLYVEROO_DB_PORT;Username=polyveroo"
info "Services PS7 (journal : gateway/logs/ps7.log)"
lancer ps7 "$RACINE" env \
    "ConnectionStrings__Jobs=$DB;Database=polyveroo_jobs" \
    "ConnectionStrings__Quotes=$DB;Database=polyveroo_quotes" \
    "ConnectionStrings__Drivers=$DB;Database=polyveroo_drivers" \
    dotnet run --no-build --project Polyveroo/Polyveroo

if [ "$LANCER_COO" = 1 ]; then
    info "Service de commande du COO, stockage $COO_STOCKAGE (journal : gateway/logs/coo.log)"
    lancer coo "$COO_DIR" env \
        ORDER_SERVICE_PORT="$COO_PORT" \
        POLYMIAM_STORAGE="$COO_STOCKAGE" \
        POLYMIAM_DB_URL="jdbc:postgresql://localhost:${POLYMIAM_DB_PORT:-5432}/polymiam" \
        mvn -q compile exec:java -Dexec.mainClass=com.polymiam.apps.OrderServiceServer
fi

info "Front (journal : gateway/logs/front.log)"
lancer front "$RACINE" dotnet run --no-build --project front-end/PolyMiam.FrontService

info "Passerelle (journal : gateway/logs/passerelle.log)"
lancer passerelle "$RACINE" env ASPNETCORE_ENVIRONMENT=Development \
    dotnet run --no-build --project gateway/Gateway --no-launch-profile --urls "http://localhost:$PASSERELLE_PORT"

info "Attente des services…"
PROBLEMES=0
for port in $PORTS_PS7; do
    attendre ps7 "$port" 90 || PROBLEMES=1
done
if [ "$LANCER_COO" = 1 ]; then
    # le premier lancement télécharge les dépendances Maven
    attendre coo "$COO_PORT" 300 || PROBLEMES=1
fi
attendre front "$FRONT_PORT" 60 || PROBLEMES=1
attendre passerelle "$PASSERELLE_PORT" 60 || PROBLEMES=1

echo
if [ "$PROBLEMES" = 0 ]; then
    info "PolyMiam est lancé"
else
    attention "PolyMiam est lancé, mais avec des services en erreur (voir ci-dessus)"
fi
cat <<EOF

  Site              http://localhost:$PASSERELLE_PORT
  Comptes de test   alice, bob, chloe, resto, admin-campus
                    mot de passe : POLYMIAM_TEST_PASSWORD dans gateway/.env
  Keycloak          http://localhost:8180/admin   (admin, KC_ADMIN_PASSWORD dans gateway/.env)
  ActiveMQ          http://localhost:8161
  Journaux          gateway/logs/

  Ctrl+C pour arrêter les services.

EOF

wait
