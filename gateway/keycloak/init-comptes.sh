#!/bin/sh
# À lancer une fois Keycloak démarré (docker compose up -d dans le dossier gateway) :
#   KC_ADMIN_PASSWORD=... POLYMIAM_TEST_PASSWORD=... ./keycloak/init-comptes.sh
# - donne le mot de passe POLYMIAM_TEST_PASSWORD aux comptes de test (aucun mot de passe n'est dans le repo)
# - range le secret du client polymiam-gateway dans les user-secrets de la passerelle
# - avec PASSERELLE_PORT=8090 (par exemple), autorise aussi la passerelle sur ce port
set -eu

cd "$(dirname "$0")/.."
: "${KC_ADMIN_PASSWORD:?définir KC_ADMIN_PASSWORD (le même que pour docker compose)}"
: "${POLYMIAM_TEST_PASSWORD:?définir POLYMIAM_TEST_PASSWORD (mot de passe des comptes de test)}"

kcadm() {
    docker compose exec -T keycloak /opt/keycloak/bin/kcadm.sh "$@"
}

# Keycloak met quelques secondes à démarrer
essais=0
until kcadm config credentials --server http://localhost:8080 --realm master \
        --user admin --password "$KC_ADMIN_PASSWORD" >/dev/null 2>&1; do
    essais=$((essais + 1))
    if [ "$essais" -ge 30 ]; then
        echo "Keycloak ne répond pas : vérifier docker compose ps et docker compose logs keycloak" >&2
        exit 1
    fi
    sleep 2
done

for compte in alice bob chloe resto admin-campus; do
    kcadm set-password -r polymiam --username "$compte" --new-password "$POLYMIAM_TEST_PASSWORD"
    echo "mot de passe posé pour $compte"
done

client=$(kcadm get clients -r polymiam -q clientId=polymiam-gateway --fields id --format csv --noquotes | tr -d '\r')

# le realm n'accepte que la passerelle sur 8080 : on ajoute l'autre port si PASSERELLE_PORT est changé
port=${PASSERELLE_PORT:-8080}
if [ "$port" != 8080 ]; then
    kcadm update "clients/$client" -r polymiam \
        -s "redirectUris=[\"http://localhost:8080/signin-oidc\",\"http://localhost:$port/signin-oidc\"]" \
        -s "attributes.\"post.logout.redirect.uris\"=http://localhost:8080/signout-callback-oidc##http://localhost:$port/signout-callback-oidc"
    echo "Keycloak accepte aussi la passerelle sur le port $port"
fi

secret=$(kcadm get "clients/$client/client-secret" -r polymiam --fields value --format csv --noquotes | tr -d '\r')
if [ -z "$secret" ]; then
    kcadm create "clients/$client/client-secret" -r polymiam >/dev/null
    secret=$(kcadm get "clients/$client/client-secret" -r polymiam --fields value --format csv --noquotes | tr -d '\r')
fi

if command -v dotnet >/dev/null 2>&1; then
    dotnet user-secrets set "Gateway:Oidc:ClientSecret" "$secret" --project Gateway >/dev/null
    echo "secret du client rangé dans les user-secrets de la passerelle"
else
    echo "dotnet introuvable, lancer à la main :"
    echo "  dotnet user-secrets set \"Gateway:Oidc:ClientSecret\" \"<secret>\" --project gateway/Gateway"
    echo "  (secret visible dans la console : Clients > polymiam-gateway > Credentials)"
fi

echo "restaurant_id de resto : à remplir dans la console (Users > resto > Attributes) avec l'id COO d'un restaurant"
