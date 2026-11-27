#!/usr/bin/env bash
# lance tout polymiam en local (docker + services), voir ./gateway/launch.sh help
set -euo pipefail

RACINE=$(cd "$(dirname "$0")/.." && pwd)
GATEWAY="$RACINE/gateway"
LOGS="$GATEWAY/logs"
PIDS_FICHIER="$LOGS/.pids"
COO_DIR=${COO_DIR:-"$(dirname "$RACINE")/coo-si4-26-27-coo-steats-group-2"}
COO_STOCKAGE=${COO_STOCKAGE:-postgres}
COO_PORT=8082
# 1 = livreur automatique dans la passerelle (option --auto)
LIVREUR_AUTO=${LIVREUR_AUTO:-0}
# 1 = le COO démarre avec des livraisons passées juste sous le seuil d'alerte (commande demo)
DEMO_ECHECS=0
FRONT_PORT=8083
PASSERELLE_PORT=${PASSERELLE_PORT:-8080}
PORTS_PS7="5001 5002 5003 5004 5034 5081"
SERVICES="ps7 coo front passerelle keycloak"

info() { printf '\033[1;32m==>\033[0m %s\n' "$*"; }
attention() { printf '\033[1;33m !\033[0m %s\n' "$*" >&2; }
erreur() {
    printf '\033[1;31mErreur :\033[0m %s\n' "$*" >&2
    exit 1
}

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

charger_env() {
    if [ ! -f "$GATEWAY/.env" ]; then
        info "Création de gateway/.env (mots de passe locaux, pas commité)"
        (
            umask 077
            echo "KC_ADMIN_PASSWORD=$(openssl rand -hex 12)"
            echo "POLYMIAM_TEST_PASSWORD=$(openssl rand -hex 8)"
        ) > "$GATEWAY/.env"
    fi
    # clé du COO pour appeler PS7 par la passerelle (ajoutée aussi aux .env créés avant elle)
    if ! grep -q '^COO_CLE_SERVICE=' "$GATEWAY/.env"; then
        echo "COO_CLE_SERVICE=$(openssl rand -hex 24)" >> "$GATEWAY/.env"
    fi
    set -a
    # shellcheck disable=SC1091
    . "$GATEWAY/.env"
    set +a
}

couleur() {
    case $1 in
        ps7) echo 36 ;;
        coo) echo 33 ;;
        front) echo 35 ;;
        passerelle) echo 32 ;;
        keycloak) echo 34 ;;
        *) echo 37 ;;
    esac
}

aide() {
    cat <<EOF
Usage : ./gateway/launch.sh <commande>

Commandes :
  start [--auto] [--logs|--trace]
                     lance Docker (ActiveMQ, PostgreSQL, Keycloak) et tous les services
                     (PS7, COO, front, passerelle) en arrière-plan
                     --auto : démo sans espace livreur, un livreur automatique accepte et livre
                     chaque commande (acceptée en 2 s, livrée en 10 s environ)
  stop               arrête les services et les conteneurs Docker
  restart [--auto] [--logs|--trace]
                     stop puis start
  reset [--yes] [--auto] [--logs|--trace]
                     remise à zéro pour une démo propre : efface les bases (missions, devis, livreurs,
                     messages ActiveMQ, comptes Keycloak inscrits, commandes du COO) puis relance tout.
                     Garde gateway/.env (mots de passe). --yes : sans confirmation
  demo [--yes] [--auto] [--trace]
                     préparation de la présentation : comme « reset --logs », et le COO démarre avec
                     des livraisons passées juste sous le seuil du taux d'échec (19 dont 3 en échec avec
                     les seuils par défaut) : une livraison en échec de plus ouvre l'alerte dans l'espace campus
  logs [service...]  affiche les journaux en couleur (Ctrl+C pour quitter)
                     services : $SERVICES (tous par défaut)
  logs --trace       suit chaque appel : page du front -> passerelle -> COO / PS7 / Keycloak
  status             montre ce qui tourne
  help               cette aide

Variables :
  PASSERELLE_PORT    port de la passerelle (8080 par défaut)
  COO_DIR            dépôt du COO (défaut : ../coo-si4-26-27-coo-steats-group-2)
  COO_STOCKAGE       postgres (défaut, les commandes survivent à un redémarrage) ou memory
  POLYVEROO_DB_PORT  port du PostgreSQL de Polyveroo (5432, ou 5433 si 5432 est pris)

Exemples :
  ./gateway/launch.sh start --logs
  PASSERELLE_PORT=8090 ./gateway/launch.sh restart
  ./gateway/launch.sh reset --yes --auto
  ./gateway/launch.sh demo --yes
  ./gateway/launch.sh logs passerelle coo
  ./gateway/launch.sh logs --trace

Les mots de passe (admin Keycloak, comptes de test alice, bob, chloe, resto, admin-campus, leo, ines)
sont dans gateway/.env, créé au premier start.
EOF
}

# ---------- logs ----------

# une ligne par appel d'API, écrite par la passerelle (Gateway/Trace.cs)
trace() {
    touch "$LOGS/passerelle.log"
    info "Trace des appels (Ctrl+C pour quitter)"
    tail -n 200 -F "$LOGS/passerelle.log" 2>/dev/null | awk '
        BEGIN { e = sprintf("%c", 27); r = e "[0m"; gris = e "[2m" }
        function teinte(nom, code) { gsub(nom " \\(", e "[1;" code "m" nom r " (") }
        /^ *TRACE / {
            sub(/^ *TRACE /, "")
            teinte("front", 35); teinte("passerelle", 32)
            sub(/^navigateur/, e "[1;35mnavigateur" r)
            teinte("coo", 33); teinte("ps7", 36); teinte("keycloak", 34)
            gsub(/ -> /, gris " -> " r)
            if (match($0, /=> [0-9]+/)) {
                statut = substr($0, RSTART + 3, RLENGTH - 3)
                c = statut + 0 >= 400 ? "31" : "32"
                $0 = substr($0, 1, RSTART - 1) gris "=>" r " " e "[" c "m" statut r substr($0, RSTART + RLENGTH)
            }
            print; fflush()
        }'
}

logs() {
    if [ "${1:-}" = "--trace" ]; then
        trace
        return
    fi
    local choix=${*:-$SERVICES} nom c
    local pids=""
    trap 'kill $pids 2>/dev/null; exit 0' INT TERM
    for nom in $choix; do
        c=$(couleur "$nom")
        case $nom in
            keycloak)
                charger_env
                compose_keycloak logs -f --tail 20 --no-log-prefix 2>&1 \
                    | awk -v p="$(printf '\033[%sm%-10s\033[0m| ' "$c" "$nom")" '{ print p $0; fflush() }' &
                ;;
            ps7 | coo | front | passerelle)
                touch "$LOGS/$nom.log"
                # les lignes de trace ont leur propre vue (logs --trace)
                tail -n 20 -F "$LOGS/$nom.log" 2>/dev/null \
                    | awk -v p="$(printf '\033[%sm%-10s\033[0m| ' "$c" "$nom")" '
                        /Gateway\.Trace\[/ { sauter = 1; next }
                        sauter && /^ *TRACE / { sauter = 0; next }
                        { sauter = 0; print p $0; fflush() }' &
                ;;
            *) erreur "service inconnu : $nom (choix : $SERVICES)" ;;
        esac
        pids="$pids $!"
    done
    wait
}

# ---------- stop ----------

services_lances() {
    [ -f "$PIDS_FICHIER" ] || return 1
    local nom pid
    while read -r nom pid; do
        kill -0 "$pid" 2>/dev/null && return 0
    done < "$PIDS_FICHIER"
    return 1
}

# PolyMiam d'après sa ligne de commande : passerelle, front, services PS7 ou COO (y compris leur « dotnet run » / mvn)
est_polymiam() {
    case $(ps -o command= -p "$1" 2>/dev/null) in
        *Gateway/bin/*/Gateway* | *gateway/Gateway* | *PolyMiam.FrontService* | *Polyveroo* | *com.polymiam.apps.OrderServiceServer*)
            return 0 ;;
    esac
    return 1
}

# services PolyMiam qui tiennent encore nos ports sans être dans .pids (lancés depuis une autre copie du dépôt,
# ou .pids perdu) : on arrête leur groupe s'il a été lancé par ce script, sinon le seul processus
restes_polymiam() {
    command -v lsof >/dev/null 2>&1 || return 0
    local port pid groupe moi
    moi=$(ps -o pgid= -p $$ 2>/dev/null | tr -d ' ')
    for port in $PASSERELLE_PORT $FRONT_PORT $PORTS_PS7 $COO_PORT; do
        for pid in $(lsof -nP -iTCP:"$port" -sTCP:LISTEN -t 2>/dev/null); do
            est_polymiam "$pid" || continue
            groupe=$(ps -o pgid= -p "$pid" 2>/dev/null | tr -d ' ')
            if [ -n "$groupe" ] && [ "$groupe" != "$moi" ] && est_polymiam "$groupe"; then
                echo "-$groupe"
            else
                echo "$pid"
            fi
        done
    done | sort -u
}

stop() {
    if [ -f "$PIDS_FICHIER" ]; then
        info "Arrêt des services"
        local nom pid
        while read -r nom pid; do
            kill -TERM -- "-$pid" 2>/dev/null || true
        done < "$PIDS_FICHIER"
        sleep 3
        while read -r nom pid; do
            kill -KILL -- "-$pid" 2>/dev/null || true
        done < "$PIDS_FICHIER"
        rm -f "$PIDS_FICHIER"
    fi
    local restes cible
    restes=$(restes_polymiam)
    if [ -n "$restes" ]; then
        info "Arrêt des services PolyMiam lancés ailleurs (autre copie du dépôt ou .pids perdu)"
        for cible in $restes; do kill -TERM -- "$cible" 2>/dev/null || true; done
        sleep 3
        for cible in $restes; do kill -KILL -- "$cible" 2>/dev/null || true; done
    fi
    if docker info >/dev/null 2>&1; then
        charger_env
        info "Arrêt de Keycloak, ActiveMQ et PostgreSQL"
        compose_keycloak stop >/dev/null 2>&1 || true
        compose_polyveroo stop >/dev/null 2>&1 || true
        if [ "$COO_STOCKAGE" = postgres ] && [ -f "$COO_DIR/docker-compose.yml" ]; then
            compose_coo stop >/dev/null 2>&1 || true
        fi
    fi
    info "Tout est arrêté"
}

# ---------- reset ----------

# efface les volumes Docker puis relance : comptes de test, restaurants et plats de démo sont recréés au start
reset() {
    if [ "${1:-}" != "--yes" ]; then
        printf 'Effacer missions, devis, livreurs, messages, comptes inscrits et commandes ? [o/N] '
        read -r reponse
        case $reponse in
            o | O | oui | y | yes) ;;
            *)
                info "Rien n'a été effacé"
                return 1
                ;;
        esac
    fi
    stop
    docker info >/dev/null 2>&1 || erreur "Docker ne tourne pas, impossible d'effacer les bases."
    charger_env
    info "Effacement de PostgreSQL et ActiveMQ de Polyveroo"
    compose_polyveroo down -v --remove-orphans
    info "Effacement de Keycloak (le realm et les comptes de test sont recréés au démarrage)"
    compose_keycloak down -v --remove-orphans
    # COO_STOCKAGE=memory : rien à effacer, il repart de ses données de démo à chaque lancement
    if [ "$COO_STOCKAGE" = postgres ] && [ -f "$COO_DIR/docker-compose.yml" ]; then
        info "Effacement de la base du COO"
        compose_coo down -v --remove-orphans
    fi
    info "Bases effacées, relance"
    start
    attention "Le navigateur garde panier et suivi (localStorage) : navigation privée ou « Effacer les données du site » pour repartir de zéro."
}

# ---------- status ----------

status() {
    local nom pid
    if [ -f "$PIDS_FICHIER" ]; then
        while read -r nom pid; do
            if kill -0 "$pid" 2>/dev/null; then
                printf '  \033[%sm%-10s\033[0m lancé (pid %s)\n' "$(couleur "$nom")" "$nom" "$pid"
            else
                printf '  \033[%sm%-10s\033[0m arrêté\n' "$(couleur "$nom")" "$nom"
            fi
        done < "$PIDS_FICHIER"
    else
        echo "  aucun service lancé par ce script"
    fi
    docker ps --format '  {{.Names}}\t{{.Status}}' 2>/dev/null | grep -E "keycloak|polyveroo" || true
}

# ---------- start ----------

lancer() {
    local nom=$1 dossier=$2
    shift 2
    (cd "$dossier" && exec nohup "$@") < /dev/null > "$LOGS/$nom.log" 2>&1 &
    echo "$nom $!" >> "$PIDS_FICHIER"
}

attendre() {
    local nom=$1 port=$2 limite=$3 essais=0 pid
    pid=$(awk -v n="$nom" '$1 == n { print $2 }' "$PIDS_FICHIER")
    until port_occupe "$port"; do
        if ! kill -0 "$pid" 2>/dev/null; then
            attention "$nom s'est arrêté, fin de gateway/logs/$nom.log :"
            tail -n 15 "$LOGS/$nom.log" >&2
            return 1
        fi
        essais=$((essais + 1))
        if [ "$essais" -ge "$limite" ]; then
            attention "$nom ne répond pas sur $port, voir gateway/logs/$nom.log"
            return 1
        fi
        sleep 1
    done
}

start() {
    command -v docker >/dev/null 2>&1 || erreur "Docker est introuvable."
    docker info >/dev/null 2>&1 || erreur "Docker ne répond pas, lance Docker Desktop."
    command -v dotnet >/dev/null 2>&1 || erreur "dotnet (SDK .NET 10) est introuvable."
    command -v curl >/dev/null 2>&1 || erreur "curl est introuvable."
    command -v openssl >/dev/null 2>&1 || erreur "openssl est introuvable."
    services_lances && erreur "c'est déjà lancé : ./gateway/launch.sh restart ou stop"

    local lancer_coo=1
    if [ ! -f "$COO_DIR/pom.xml" ]; then
        lancer_coo=0
        attention "Dépôt du COO introuvable ($COO_DIR) : pas de restaurants ni de commandes."
        attention "Indique-le avec COO_DIR=/chemin/du/depot ./gateway/launch.sh start"
    elif ! command -v mvn >/dev/null 2>&1; then
        erreur "Maven (mvn) est introuvable, il faut Java et Maven pour le COO."
    fi
    case "$COO_STOCKAGE" in
        memory | postgres) ;;
        *) erreur "COO_STOCKAGE doit valoir memory ou postgres." ;;
    esac

    local ports="$PASSERELLE_PORT $FRONT_PORT $PORTS_PS7" occupes="" port
    [ "$lancer_coo" = 1 ] && ports="$ports $COO_PORT"
    for port in $ports; do
        if port_occupe "$port"; then
            occupes="$occupes\n  - $port : $(qui_ecoute "$port")"
        fi
    done
    if [ -n "$occupes" ]; then
        printf '\033[1;31mErreur :\033[0m ports déjà pris :%b\n' "$occupes" >&2
        if [ -n "$(restes_polymiam)" ]; then
            echo "C'est PolyMiam lancé ailleurs (une autre copie du dépôt ?) : ./gateway/launch.sh stop l'arrête." >&2
        elif port_occupe "$PASSERELLE_PORT"; then
            echo "Sur $PASSERELLE_PORT c'est souvent l'ancienne passerelle du COO (ApiGatewayServer) : arrête-la," >&2
            echo "ou change de port : PASSERELLE_PORT=8090 ./gateway/launch.sh start" >&2
        fi
        exit 1
    fi

    mkdir -p "$LOGS"
    rm -f "$PIDS_FICHIER"
    charger_env

    # ---- docker ----
    if [ "$lancer_coo" = 1 ] && [ "$COO_STOCKAGE" = postgres ]; then
        info "PostgreSQL du COO"
        compose_coo up -d
    fi

    # la base du COO prend aussi 5432
    if [ -z "${POLYVEROO_DB_PORT:-}" ]; then
        if [ -n "$(compose_polyveroo ps -q --status running postgres 2>/dev/null)" ]; then
            POLYVEROO_DB_PORT=$(compose_polyveroo port postgres 5432 | sed 's/.*://')
        elif port_occupe 5432; then
            POLYVEROO_DB_PORT=5433
            attention "5432 est pris par $(qui_ecoute 5432), PostgreSQL de Polyveroo sur 5433"
        else
            POLYVEROO_DB_PORT=5432
        fi
    fi
    export POLYVEROO_DB_PORT

    info "ActiveMQ et PostgreSQL de Polyveroo (port $POLYVEROO_DB_PORT)"
    compose_polyveroo up -d
    info "Keycloak (port 8180)"
    compose_keycloak up -d

    info "Attente de Keycloak…"
    local essais=0
    until curl -sf -o /dev/null http://localhost:8180/realms/polymiam/.well-known/openid-configuration; do
        essais=$((essais + 1))
        [ "$essais" -ge 180 ] && erreur "Keycloak ne démarre pas : ./gateway/launch.sh logs keycloak"
        sleep 1
    done

    info "Comptes de test Keycloak"
    if ! PASSERELLE_PORT="$PASSERELLE_PORT" "$GATEWAY/keycloak/init-comptes.sh" > "$LOGS/keycloak-init.log" 2>&1; then
        cat "$LOGS/keycloak-init.log" >&2
        erreur "init Keycloak ratée. Si gateway/.env a changé depuis la création du conteneur :
docker compose -f gateway/compose.yaml down -v"
    fi

    # ---- build ----
    # une seule fois avant de lancer, sinon les builds se marchent dessus sur la SharedLibrary
    info "Compilation .NET (gateway/logs/build.log)"
    {
        dotnet build "$RACINE/Polyveroo/Polyveroo.slnx" -v q
        dotnet build "$RACINE/front-end/Front.slnx" -v q
        dotnet build "$GATEWAY/Gateway/Gateway.csproj" -v q
    } > "$LOGS/build.log" 2>&1 || erreur "la compilation a échoué, voir gateway/logs/build.log"

    # ---- services ----
    # le COO appelle PS7 par la passerelle avec cette clé (exportée : elle n'apparaît pas dans ps)
    export PS7_GATEWAY_KEY="$COO_CLE_SERVICE" Gateway__CleServiceCoo="$COO_CLE_SERVICE"
    # set -m : un groupe de processus par service pour pouvoir tout tuer au stop
    set -m
    local db="Host=localhost;Port=$POLYVEROO_DB_PORT;Username=polyveroo"
    info "Services PS7"
    lancer ps7 "$RACINE" env \
        "ConnectionStrings__Jobs=$db;Database=polyveroo_jobs" \
        "ConnectionStrings__Quotes=$db;Database=polyveroo_quotes" \
        "ConnectionStrings__Drivers=$db;Database=polyveroo_drivers" \
        dotnet run --no-build --project Polyveroo/Polyveroo
    if [ "$lancer_coo" = 1 ]; then
        info "COO (stockage $COO_STOCKAGE)"
        lancer coo "$COO_DIR" env \
            ORDER_SERVICE_PORT="$COO_PORT" \
            POLYMIAM_STORAGE="$COO_STOCKAGE" \
            PS7_GATEWAY_URL="http://localhost:$PASSERELLE_PORT" \
            POLYMIAM_DB_URL="jdbc:postgresql://localhost:${POLYMIAM_DB_PORT:-5432}/polymiam" \
            POLYMIAM_DEMO_ECHECS="$([ "$DEMO_ECHECS" = 1 ] && echo true || echo false)" \
            mvn -q compile exec:java -Dexec.mainClass=com.polymiam.apps.OrderServiceServer
    fi
    info "Front"
    lancer front "$RACINE" dotnet run --no-build --project front-end/PolyMiam.FrontService
    info "Passerelle"
    local auto=false
    [ "$LIVREUR_AUTO" = 1 ] && auto=true
    lancer passerelle "$RACINE" env ASPNETCORE_ENVIRONMENT=Development Gateway__LivreurAuto="$auto" \
        dotnet run --no-build --project gateway/Gateway --no-launch-profile --urls "http://localhost:$PASSERELLE_PORT"
    set +m

    info "Attente des services…"
    local problemes=0
    for port in $PORTS_PS7; do
        attendre ps7 "$port" 90 || problemes=1
    done
    if [ "$lancer_coo" = 1 ]; then
        # long au premier lancement (dépendances maven)
        attendre coo "$COO_PORT" 300 || problemes=1
    fi
    attendre front "$FRONT_PORT" 60 || problemes=1
    attendre passerelle "$PASSERELLE_PORT" 60 || problemes=1

    echo
    if [ "$problemes" = 0 ]; then
        info "PolyMiam est lancé"
        [ "$LIVREUR_AUTO" = 1 ] && info "Livreur automatique actif : les commandes sont acceptées et livrées sans l'espace livreur"
        if [ "$DEMO_ECHECS" = 1 ] && [ "$lancer_coo" = 1 ]; then
            local resume
            resume=$(grep -o 'Démo alertes : .*' "$LOGS/coo.log" | tail -n 1 || true)
            info "${resume:-Démo alertes : livraisons passées chargées dans le COO}"
        fi
    else
        attention "PolyMiam est lancé mais des services sont en erreur (voir au-dessus)"
    fi
    cat <<EOF

  Site              http://localhost:$PASSERELLE_PORT
  Espace livreur    http://localhost:$PASSERELLE_PORT/pages/livreur/  (leo, ines)
  Espace campus     http://localhost:$PASSERELLE_PORT/pages/campus/   (admin-campus)
  Comptes de test   alice, bob, chloe, resto, admin-campus, leo, ines (POLYMIAM_TEST_PASSWORD dans gateway/.env)
  Keycloak          http://localhost:8180/admin (admin, KC_ADMIN_PASSWORD dans gateway/.env)
  ActiveMQ          http://localhost:8161

  ./gateway/launch.sh logs   pour les journaux
  ./gateway/launch.sh stop   pour tout arrêter

EOF
}

# ---------- main ----------

# --auto, --yes, --logs, --trace dans n'importe quel ordre
OUI=""
SUITE=""
options_lancement() {
    local option
    for option in "$@"; do
        case $option in
            --auto) LIVREUR_AUTO=1 ;;
            --yes) OUI=--yes ;;
            --logs | --trace) SUITE=$option ;;
            *)
                aide
                exit 1
                ;;
        esac
    done
}

suite_start() {
    case $SUITE in
        --logs) logs ;;
        --trace) logs --trace ;;
    esac
}

commande=${1:-help}
[ $# -gt 0 ] && shift
case "$commande" in
    start)
        options_lancement "$@"
        start
        suite_start
        ;;
    stop) stop ;;
    restart)
        options_lancement "$@"
        stop
        start
        suite_start
        ;;
    reset)
        options_lancement "$@"
        reset "$OUI" || exit 0
        suite_start
        ;;
    demo)
        # reset --logs par défaut, --trace reste possible
        SUITE=--logs
        options_lancement "$@"
        DEMO_ECHECS=1
        reset "$OUI" || exit 0
        suite_start
        ;;
    reset)
        oui=""
        if [ "${1:-}" = "--yes" ]; then
            oui="--yes"
            shift
        fi
        reset "$oui" || exit 0
        suite_start "${1:-}"
        ;;
    logs) logs "$@" ;;
    status) status ;;
    help | -h | --help) aide ;;
    *)
        aide
        exit 1
        ;;
esac
