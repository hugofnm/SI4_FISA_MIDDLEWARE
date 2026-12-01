#!/usr/bin/env python3
# lance tout polymiam en local : ./gateway/launch.py start | stop | reset | status | trace | logs [steats] [livraison]
import os, re, secrets, signal, socket, subprocess, sys, time, urllib.request
from pathlib import Path

RACINE = Path(__file__).resolve().parent.parent
GATEWAY, COO = RACINE / "gateway", RACINE.parent / "coo-si4-26-27-coo-steats-group-2"
LOGS = GATEWAY / "logs"
PIDS = LOGS / ".pids"
COMPOSES = [COO / "docker-compose.yml", RACINE / "Polyveroo/compose.yaml", GATEWAY / "compose.yaml"]
PORTS = {"ps7": [5001, 5002, 5003, 5004, 5034, 5081], "coo": [8082], "front": [8083], "passerelle": [8080]}
DB = "Host=localhost;Port=5433;Username=polyveroo;Database=polyveroo_"
os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", POLYVEROO_DB_PORT="5433")  # le COO prend 5432
# dotnet installé par le script de microsoft (~/.dotnet) n'est pas forcément dans le PATH
os.environ["PATH"] += os.pathsep + str(Path.home() / ".dotnet")


def info(message):
    print(f"\033[1;32m==>\033[0m {message}", flush=True)


def erreur(message):
    sys.exit(f"\033[1;31mErreur :\033[0m {message}")


def port_occupe(port):
    try:
        socket.create_connection(("127.0.0.1", port), timeout=0.5).close()
        return True
    except OSError:
        return False


def keycloak_pret():
    try:
        return bool(urllib.request.urlopen("http://localhost:8180/realms/polymiam/.well-known/openid-configuration"))
    except Exception:
        return False


def attendre(test, secondes):
    for _ in range(secondes):
        if test():
            return True
        time.sleep(1)
    return False


def compose(*args):
    for fichier in COMPOSES:
        subprocess.run(["docker", "compose", "-f", fichier, *args], check=args[0] != "stop")


def executer(commande, log, cwd=RACINE):
    with open(LOGS / log, "w") as f:
        if subprocess.run(commande, cwd=cwd, stdout=f, stderr=f).returncode != 0:
            erreur(f"{' '.join(map(str, commande))} a échoué, voir gateway/logs/{log}")


# mots de passe locaux dans gateway/.env (créé la première fois, pas commité)
def charger_env():
    env = GATEWAY / ".env"
    if not env.exists():
        env.write_text(f"KC_ADMIN_PASSWORD={secrets.token_hex(12)}\nPOLYMIAM_TEST_PASSWORD={secrets.token_hex(8)}\n"
                       f"COO_CLE_SERVICE={secrets.token_hex(24)}\n")
        env.chmod(0o600)
    os.environ.update(ligne.split("=", 1) for ligne in env.read_text().splitlines() if "=" in ligne)


def pids():
    return [(nom, int(pid)) for nom, pid in map(str.split, PIDS.read_text().splitlines())] if PIDS.exists() else []


def vivant(pid):
    try:
        os.kill(pid, 0)
        return True
    except OSError:
        return False


def lancer(nom, dossier, commande, **env):
    # nouvelle session = un groupe de processus par service, pour tout tuer au stop
    p = subprocess.Popen(commande, cwd=dossier, stdin=subprocess.DEVNULL, stdout=open(LOGS / f"{nom}.log", "w"),
                         stderr=subprocess.STDOUT, start_new_session=True, env={**os.environ, **env})
    with open(PIDS, "a") as f:
        f.write(f"{nom} {p.pid}\n")
    return p


def start():
    if any(vivant(pid) for _, pid in pids()):
        erreur("c'est déjà lancé : ./gateway/launch.py stop")
    occupes = [str(port) for ports in PORTS.values() for port in ports if port_occupe(port)]
    if occupes:
        erreur(f"ports déjà pris : {', '.join(occupes)}")
    LOGS.mkdir(exist_ok=True)
    PIDS.unlink(missing_ok=True)
    charger_env()

    info("Docker : PostgreSQL, ActiveMQ et Keycloak")
    compose("up", "-d")
    if not attendre(keycloak_pret, 180):
        erreur("Keycloak ne démarre pas")
    info("Comptes de test Keycloak")
    executer([GATEWAY / "keycloak/init-comptes.sh"], "keycloak-init.log")
    # une seule fois avant de lancer, sinon les builds se marchent dessus sur la SharedLibrary
    info("Compilation .NET")
    for projet in ["Polyveroo/Polyveroo.slnx", "front-end/Front.slnx", "gateway/Gateway/Gateway.csproj"]:
        executer(["dotnet", "build", projet, "-v", "q"], "build.log")

    info("Services PS7, COO, front et passerelle")
    cle = os.environ["COO_CLE_SERVICE"]  # le COO appelle PS7 par la passerelle avec cette clé
    run = ["dotnet", "run", "--no-build", "--project"]
    services = {
        "ps7": lancer("ps7", RACINE, run + ["Polyveroo/Polyveroo"], ConnectionStrings__Jobs=DB + "jobs",
                      ConnectionStrings__Quotes=DB + "quotes", ConnectionStrings__Drivers=DB + "drivers"),
        "coo": lancer("coo", COO, ["mvn", "-q", "compile", "exec:java", "-Dexec.mainClass=com.polymiam.apps.OrderServiceServer"],
                      ORDER_SERVICE_PORT="8082", PS7_GATEWAY_URL="http://localhost:8080", PS7_GATEWAY_KEY=cle),
        "front": lancer("front", RACINE, run + ["front-end/PolyMiam.FrontService"]),
        "passerelle": lancer("passerelle", RACINE, run + ["gateway/Gateway", "--no-launch-profile", "--urls", "http://localhost:8080"],
                             ASPNETCORE_ENVIRONMENT="Development", Gateway__CleServiceCoo=cle),
    }
    # le COO est long au premier lancement (dépendances maven)
    info("Attente des services…")
    for nom, ports in PORTS.items():
        for port in ports:
            attendre(lambda: port_occupe(port) or services[nom].poll() is not None, 300)
            if not port_occupe(port):
                erreur(f"{nom} ne répond pas sur {port}, voir gateway/logs/{nom}.log")
    info("PolyMiam est lancé sur http://localhost:8080 (mots de passe dans gateway/.env)")


def stop():
    info("Arrêt des services")
    for sig in (signal.SIGTERM, signal.SIGKILL):
        for _, pid in pids():
            try:
                os.killpg(pid, sig)
            except OSError:
                pass
        time.sleep(3 if pids() and sig == signal.SIGTERM else 0)
    PIDS.unlink(missing_ok=True)
    charger_env()
    compose("stop")


# arrête tout et efface les bases (volumes docker), les données de démo sont recréées au prochain start
def reset():
    if input("Effacer toutes les bases ? [o/N] ").strip().lower() in ("o", "oui"):
        stop()
        compose("down", "-v", "--remove-orphans")


def status():
    for nom, pid in pids():
        print(f"  {nom:<10} {'lancé' if vivant(pid) else 'arrêté'} (pid {pid})", flush=True)
    subprocess.run(["docker", "ps", "--format", "  {{.Names}}\t{{.Status}}"])


# une ligne par appel d'API écrite par la passerelle (Gateway/Trace.cs) : front -> passerelle -> COO / PS7 / Keycloak
def trace():
    couleurs = {"navigateur": 35, "front": 35, "passerelle": 32, "coo": 33, "ps7": 36, "keycloak": 34}
    LOGS.mkdir(exist_ok=True)
    (LOGS / "passerelle.log").touch()
    tail = subprocess.Popen(["tail", "-n", "200", "-F", LOGS / "passerelle.log"], stdout=subprocess.PIPE, text=True,
                            errors="replace")
    try:
        for ligne in tail.stdout:
            if re.match(r" *TRACE ", ligne):
                ligne = re.sub(r"^navigateur|\b(front|passerelle|coo|ps7|keycloak)(?= \()",
                               lambda m: f"\033[1;{couleurs[m[0]]}m{m[0]}\033[0m", re.sub(r"^ *TRACE ", "", ligne.rstrip()))
                ligne = ligne.replace(" -> ", "\033[2m -> \033[0m")
                ligne = re.sub(r"=> ([0-9]+)", lambda m: f"\033[2m=>\033[0m \033[{31 if int(m[1]) >= 400 else 32}m{m[1]}\033[0m",
                               ligne, count=1)
                print(ligne, flush=True)
    except KeyboardInterrupt:
        tail.terminate()


def logs():
    cotes = {"coo": ("coo", 33), "ps7": ("ps7", 36)}
    choix = sys.argv[2:] or list(cotes)
    if any(c not in cotes for c in choix):
        erreur("usage : ./gateway/launch.py logs [coo] [ps7]")
    LOGS.mkdir(exist_ok=True)
    fichiers = {str(LOGS / f"{cotes[c][0]}.log"): f"\033[{cotes[c][1]}m{c:<9}\033[0m| " for c in choix}
    for fichier in fichiers:
        Path(fichier).touch()
    # avec plusieurs fichiers, tail écrit « ==> fichier <== » quand il change de fichier
    tail = subprocess.Popen(["tail", "-n", "20", "-F", *fichiers], stdout=subprocess.PIPE, text=True, errors="replace")
    prefixe = next(iter(fichiers.values()))
    try:
        for ligne in tail.stdout:
            entete = re.match(r"==> (.*) <==$", ligne.strip())
            if entete:
                prefixe = fichiers.get(entete[1], prefixe)
            elif ligne.strip():
                print(prefixe + ligne.rstrip(), flush=True)
    except KeyboardInterrupt:
        tail.terminate()


commandes = {"start": start, "stop": stop, "reset": reset, "status": status, "trace": trace, "logs": logs}
if len(sys.argv) < 2 or sys.argv[1] not in commandes or (len(sys.argv) > 2 and sys.argv[1] != "logs"):
    erreur("usage : ./gateway/launch.py start | stop | reset | status | trace | logs [coo] [ps7]")
commandes[sys.argv[1]]()
