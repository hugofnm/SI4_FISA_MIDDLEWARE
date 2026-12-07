import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";

const source = await readFile(new URL("../public/utils/suivi-direct.js", import.meta.url), "utf8");
const { ecouterSuivi } = await import(`data:text/javascript;base64,${Buffer.from(source).toString("base64")}`);

class FausseEventSource {
    static instances = [];

    constructor(url) {
        this.url = url;
        this.ferme = false;
        this.ecouteurs = new Map();
        FausseEventSource.instances.push(this);
    }

    addEventListener(type, callback) {
        this.ecouteurs.set(type, callback);
    }

    emettre(type, data) {
        this.ecouteurs.get(type)?.({ data });
    }

    close() {
        this.ferme = true;
    }
}

globalThis.EventSource = FausseEventSource;

test("ouvre le flux de la passerelle pour la commande, jamais le broker", () => {
    globalThis.window = { setTimeout, clearTimeout };
    const arreter = ecouterSuivi("3f2b8c1e-5d47-4a9e-9c21-7b6e0d4a2841", {});
    const flux = FausseEventSource.instances.at(-1);
    assert.equal(flux.url, "/api/suivi/3f2b8c1e-5d47-4a9e-9c21-7b6e0d4a2841");
    assert.doesNotMatch(source, /WebSocket|61614|stomp/i);
    arreter();
    assert.equal(flux.ferme, true);
});

test("transmet l'abonnement, les positions et les étapes envoyées par la passerelle", () => {
    globalThis.window = { setTimeout, clearTimeout };
    const positions = [];
    const etapes = [];
    let connexions = 0;
    const arreter = ecouterSuivi("commande", {
        connexion: () => connexions++,
        position: position => positions.push(position),
        etape: statut => etapes.push(statut)
    });
    const flux = FausseEventSource.instances.at(-1);
    flux.emettre("pret", "{}");
    flux.emettre("position", '{"latitude":45.7,"longitude":4.8,"name":null}');
    flux.emettre("position", "pas du json");
    flux.emettre("etape", '{"statut":"DELIVERED"}');
    assert.equal(connexions, 1);
    assert.deepEqual(positions, [{ latitude: 45.7, longitude: 4.8, name: null }]);
    assert.deepEqual(etapes, ["DELIVERED"]);
    arreter();
});

test("se reconnecte après une erreur et s'arrête définitivement à la fermeture", () => {
    const minuteries = [];
    globalThis.window = {
        setTimeout: (callback, delai) => {
            minuteries.push({ callback, delai });
            return minuteries.length;
        },
        clearTimeout: () => {}
    };
    let coupures = 0;
    const arreter = ecouterSuivi("commande", { deconnexion: () => coupures++ });
    const premier = FausseEventSource.instances.at(-1);
    premier.emettre("error");
    assert.equal(premier.ferme, true);
    assert.equal(coupures, 1);
    assert.equal(minuteries[0].delai, 2_000);
    minuteries[0].callback();
    const reconnexion = FausseEventSource.instances.at(-1);
    assert.notEqual(reconnexion, premier);
    arreter();
    assert.equal(reconnexion.ferme, true);
    reconnexion.emettre("error");
    assert.equal(minuteries.length, 1);
});
