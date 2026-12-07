#!/bin/sh
# mots de passe des comptes de test + secret du client dans les user-secrets + client de service du COO (appelé par launch.py)
set -eu

cd "$(dirname "$0")/.."
: "${KC_ADMIN_PASSWORD:?définir KC_ADMIN_PASSWORD (le même que pour docker compose)}"
: "${POLYMIAM_TEST_PASSWORD:?définir POLYMIAM_TEST_PASSWORD (mot de passe des comptes de test)}"
: "${COO_CLIENT_SECRET:?définir COO_CLIENT_SECRET (secret du client polymiam-coo, donné au COO)}"

# Git Bash convertit sinon le chemin du programme dans le conteneur en chemin Windows.
export MSYS_NO_PATHCONV=1

kcadm() {
    docker compose exec -T keycloak /opt/keycloak/bin/kcadm.sh "$@"
}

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

# le realm n'est importé qu'une fois, donc on rajoute les livreurs à la main si keycloak tournait déjà avant
if ! kcadm get roles/livreur -r polymiam >/dev/null 2>&1; then
    kcadm create roles -r polymiam -s name=livreur -s 'description=Livreur PolyVeroo' >/dev/null 2>&1
    echo "rôle livreur ajouté"
fi
for livreur in "leo Léo Livreur" "ines Inès Livreuse"; do
    set -- $livreur
    if [ -z "$(kcadm get users -r polymiam -q username="$1" -q exact=true --fields id --format csv --noquotes | tr -d '\r')" ]; then
        kcadm create users -r polymiam -s username="$1" -s enabled=true -s firstName="$2" -s lastName="$3" \
            -s email="$1@polymiam.test" -s emailVerified=true -s 'attributes.campus_status=["STUDENT"]' >/dev/null 2>&1
        kcadm add-roles -r polymiam --uusername "$1" --rolename livreur
        echo "livreur $1 ajouté"
    fi
done

for compte in alice bob chloe resto admin-campus leo ines; do
    kcadm set-password -r polymiam --username "$compte" --new-password "$POLYMIAM_TEST_PASSWORD"
    echo "mot de passe posé pour $compte"
done

client=$(kcadm get clients -r polymiam -q clientId=polymiam-gateway --fields id --format csv --noquotes | tr -d '\r')

# si la passerelle n'est pas sur 8080 il faut l'ajouter dans les redirect uris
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

# client de service du COO : jeton client_credentials avec le rôle ps7-client et l'audience polymiam-gateway,
# vérifié par la passerelle sur /api/service/ps7. Ajouté ici aussi si le realm avait été importé avant
if ! kcadm get roles/ps7-client -r polymiam >/dev/null 2>&1; then
    kcadm create roles -r polymiam -s name=ps7-client -s 'description=Service autorisé à appeler PS7 par la passerelle (COO)' >/dev/null 2>&1
    echo "rôle ps7-client ajouté"
fi
coo=$(kcadm get clients -r polymiam -q clientId=polymiam-coo --fields id --format csv --noquotes | tr -d '\r')
if [ -z "$coo" ]; then
    kcadm create clients -r polymiam -s clientId=polymiam-coo -s 'name=COO PolyMiam (service à service)' -s enabled=true \
        -s publicClient=false -s serviceAccountsEnabled=true -s standardFlowEnabled=false \
        -s implicitFlowEnabled=false -s directAccessGrantsEnabled=false -s 'attributes."access.token.lifespan"=300' \
        -s 'protocolMappers=[{"name":"audience passerelle","protocol":"openid-connect","protocolMapper":"oidc-audience-mapper","config":{"included.custom.audience":"polymiam-gateway","access.token.claim":"true","id.token.claim":"false"}},{"name":"roles","protocol":"openid-connect","protocolMapper":"oidc-usermodel-realm-role-mapper","config":{"claim.name":"roles","multivalued":"true","jsonType.label":"String","access.token.claim":"true","id.token.claim":"false","userinfo.token.claim":"false"}}]' >/dev/null
    coo=$(kcadm get clients -r polymiam -q clientId=polymiam-coo --fields id --format csv --noquotes | tr -d '\r')
    echo "client polymiam-coo ajouté"
fi
kcadm add-roles -r polymiam --uusername service-account-polymiam-coo --rolename ps7-client
# même secret que celui que launch.py donne au COO (gateway/.env)
kcadm update "clients/$coo" -r polymiam -s "secret=$COO_CLIENT_SECRET"
echo "secret du client polymiam-coo posé"

echo "restaurant_id de resto : à remplir dans la console (Users > resto > Attributes) avec l'id COO d'un restaurant"
