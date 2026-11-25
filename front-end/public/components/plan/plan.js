// petite surcouche Leaflet pour les pages livreur et campus

export function positionValide(position) {
    return Boolean(position) && Number.isFinite(Number(position.latitude)) && Number.isFinite(Number(position.longitude))
        && !(Number(position.latitude) === 0 && Number(position.longitude) === 0);
}

function coordonnees(position) {
    return [Number(position.latitude), Number(position.longitude)];
}

function couleurSecondaire() {
    return getComputedStyle(document.documentElement).getPropertyValue("--couleur-sombre").trim() || "#333";
}

function couleurTrajet() {
    return getComputedStyle(document.documentElement).getPropertyValue("--couleur-vert").trim() || "green";
}

export class Plan {
    constructor(element, secours) {
        this.reperes = new Map();
        this.trajets = new Map();
        this.dejaCadre = false;
        if (!window.L) {
            if (secours) secours.hidden = false;
            return;
        }
        this.carte = window.L.map(element, { scrollWheelZoom: false });
        const tuiles = window.L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
            maxZoom: 19,
            attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'
        });
        tuiles.addTo(this.carte);
        if (secours) tuiles.on("tileerror", () => { secours.hidden = false; });
        this.carte.setView([45.7852, 4.8419], 15);
    }

    // type : "" (restaurant), "destination", "livreur", "hors-ligne", "station" (Vélo'v)
    placer(cle, position, libelle, type = "") {
        if (!this.carte || !positionValide(position)) return;
        const existant = this.reperes.get(cle);
        if (existant && existant.type === type && existant.libelle === libelle) {
            existant.repere.setLatLng(coordonnees(position));
            return;
        }
        existant?.repere.remove();
        const icone = window.L.divIcon({
            className: "",
            html: `<span class="plan__repere ${type ? `plan__repere--${type}` : ""}" aria-hidden="true"></span>`,
            iconSize: [24, 24],
            iconAnchor: [12, 12]
        });
        const repere = window.L.marker(coordonnees(position), { icon: icone, title: libelle, alt: libelle });
        const texte = document.createElement("span");
        texte.textContent = libelle;
        repere.bindTooltip(texte, { permanent: true, direction: "top", offset: [0, -12], className: "plan__infobulle" });
        repere.addTo(this.carte);
        this.reperes.set(cle, { repere, type, libelle });
    }

    // suitLaRoute : trait plein (tracé ORS), sinon pointillés (ligne droite entre les étapes)
    // secondaire : en gris foncé, pour le trajet du livreur jusqu'au restaurant
    tracer(cle, positions, suitLaRoute = false, secondaire = false) {
        if (!this.carte) return;
        this.trajets.get(cle)?.remove();
        const points = positions.filter(positionValide).map(coordonnees);
        if (points.length < 2) {
            this.trajets.delete(cle);
            return;
        }
        this.trajets.set(cle, window.L.polyline(points, {
            color: secondaire ? couleurSecondaire() : couleurTrajet(), weight: 4,
            opacity: suitLaRoute ? 0.85 : 0.7, dashArray: suitLaRoute ? null : "6 8"
        }).addTo(this.carte));
    }

    // enlève tout ce qui n'est pas dans cles
    garder(cles) {
        for (const [cle, { repere }] of this.reperes) {
            if (!cles.has(cle)) {
                repere.remove();
                this.reperes.delete(cle);
            }
        }
        for (const [cle, trajet] of this.trajets) {
            if (!cles.has(cle)) {
                trajet.remove();
                this.trajets.delete(cle);
            }
        }
    }

    cadrer(positions, forcer = false) {
        if (!this.carte || (this.dejaCadre && !forcer)) return;
        const points = positions.filter(positionValide).map(coordonnees);
        if (points.length === 0) return;
        // la carte a pu changer de taille depuis sa création ; cachée elle fait 0 px, on cadrera plus tard
        this.carte.invalidateSize();
        if (this.carte.getSize().x === 0) return;
        if (points.length === 1) {
            this.carte.setView(points[0], 16);
        } else {
            this.carte.fitBounds(points, { padding: [48, 48], maxZoom: 17 });
        }
        this.dejaCadre = true;
    }

    redimensionner() {
        this.carte?.invalidateSize();
    }
}
