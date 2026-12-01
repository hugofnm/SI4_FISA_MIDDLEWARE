FROM apache/activemq:6.2.1

USER root
# Conserver la configuration fournie par ActiveMQ et ajouter une politique
# limitée aux topics de suivi. Faire échouer le build si le modèle change.
RUN set -eu; \
    config=/opt/apache-activemq/conf/activemq.xml; \
    grep -q '<broker xmlns=.*brokerName="localhost"' "$config"; \
    grep -q '<policyEntry topic=">"' "$config"; \
    grep -q 'ws://0.0.0.0:61614' "$config" || sed -i '/<\/transportConnectors>/i\            <transportConnector name="ws" uri="ws://0.0.0.0:61614"/>' "$config"; \
    sed -i 's/<broker xmlns=\(.*\) brokerName="localhost"/<broker schedulePeriodForDestinationPurge="60000" xmlns=\1 brokerName="localhost"/' "$config"; \
    sed -i '/<policyEntry topic=">"/i\                <policyEntry topic="polyveroo.delivery.tracking.>" gcInactiveDestinations="true" inactiveTimoutBeforeGC="86400000" />' "$config"; \
    grep -q 'schedulePeriodForDestinationPurge="60000"' "$config"; \
    grep -q 'ws://0.0.0.0:61614' "$config"; \
    grep -q 'topic="polyveroo.delivery.tracking.>" gcInactiveDestinations="true"' "$config"
USER activemq
