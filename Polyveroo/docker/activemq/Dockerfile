FROM apache/activemq:6.2.1

USER root
# Part de la configuration fournie par ActiveMQ et la modifie (le build échoue si le modèle change) :
# - seul OpenWire (61616) reste ouvert : plus de WebSocket/STOMP pour le navigateur, plus d'AMQP ni de MQTT.
#   Le navigateur reçoit le suivi par la passerelle (GET /api/suivi/{orderId}) ;
# - plus de connexion anonyme : un compte « polyveroo » (JobService, TrackingService) qui publie et un compte
#   « lecteur » (passerelle, TrackingClient) qui ne peut que s'abonner. Les mots de passe viennent des variables
#   d'environnement POLYVEROO_BROKER_PS7_PASSWORD et POLYVEROO_BROKER_LECTEUR_PASSWORD du conteneur, lues par le
#   PropertyPlaceholderConfigurer de activemq.xml ;
# - la console web (8161) prend le mot de passe ACTIVEMQ_WEB_PASSWORD (géré par l'entrypoint de l'image) ;
# - les topics de suivi sans abonné ni message sont supprimés après 24 h.
COPY securite.xml /tmp/securite.xml
RUN set -eu; \
    config=/opt/apache-activemq/conf/activemq.xml; \
    grep -q '<broker xmlns=.*brokerName="localhost"' "$config"; \
    grep -q '<policyEntry topic=">"' "$config"; \
    grep -q 'PropertyPlaceholderConfigurer' "$config"; \
    grep -q '<transportConnector name="openwire"' "$config"; \
    sed -i '/<transportConnector name="\(amqp\|stomp\|mqtt\|ws\)"/d' "$config"; \
    sed -i 's/<broker xmlns=\(.*\) brokerName="localhost"/<broker schedulePeriodForDestinationPurge="60000" xmlns=\1 brokerName="localhost"/' "$config"; \
    sed -i '/<policyEntry topic=">"/i\                <policyEntry topic="polyveroo.delivery.tracking.>" gcInactiveDestinations="true" inactiveTimoutBeforeGC="86400000" />' "$config"; \
    sed -i '/<\/broker>/e cat /tmp/securite.xml' "$config"; \
    rm /tmp/securite.xml; \
    grep -q 'schedulePeriodForDestinationPurge="60000"' "$config"; \
    grep -q 'topic="polyveroo.delivery.tracking.>" gcInactiveDestinations="true"' "$config"; \
    grep -q '<simpleAuthenticationPlugin anonymousAccessAllowed="false">' "$config"; \
    ! grep -q '<transportConnector name="\(amqp\|stomp\|mqtt\|ws\)"' "$config"; \
    test "$(grep -c '<transportConnector ' "$config")" = 1
USER activemq
