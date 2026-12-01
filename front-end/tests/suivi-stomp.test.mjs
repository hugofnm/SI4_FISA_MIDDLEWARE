import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";

const source = await readFile(new URL("../public/utils/suivi-stomp.js", import.meta.url), "utf8");
const { ecouterSuivi } = await import(`data:text/javascript;base64,${Buffer.from(source).toString("base64")}`);

class FausseWebSocket {
    static OPEN = 1;
    static instances = [];

    constructor(url, protocole) {
        this.url = url;
        this.protocole = protocole;
        this.readyState = 0;
        this.ecouteurs = new Map();
        this.envois = [];
        FausseWebSocket.instances.push(this);
    }

    addEventListener(type, callback) {
        this.ecouteurs.set(type, callback);
    }

    emettre(type, data) {
        this.ecouteurs.get(type)?.({ data });
    }

    send(frame) {
        this.envois.push(frame);
    }

    close() {
        this.readyState = 3;
        this.emettre("close");
    }
}

test("souscrit au topic de la livraison puis reçoit les messages STOMP", () => {
    globalThis.location = { protocol: "http:", hostname: "localhost" };
    globalThis.WebSocket = FausseWebSocket;
    globalThis.window = { setTimeout, clearTimeout };
    const messages = [];
    const types = [];
    let connexions = 0;
    const arreter = ecouterSuivi("abc-123", {
        connexion: () => connexions++,
        message: (corps, entetes) => {
            messages.push(JSON.parse(corps));
            types.push(entetes.type);
        }
    });
    const socket = FausseWebSocket.instances.at(-1);
    assert.equal(socket.url, "ws://127.0.0.1:61614/stomp");
    assert.equal(socket.protocole, "stomp");
    socket.readyState = FausseWebSocket.OPEN;
    socket.emettre("open");
    assert.match(socket.envois[0], /^CONNECT\n/);
    socket.emettre("message", "CONNECTED\nversion:1.2\n\n\0");
    assert.match(socket.envois[1], /destination:\/topic\/polyveroo\.delivery\.tracking\.abc-123/);
    socket.emettre("message", "RECEIPT\nreceipt-id:suivi-pret\n\n\0");
    assert.equal(connexions, 1);
    socket.emettre("message", 'MESSAGE\ndestination:/topic/test\ntype:PositionUpdated\n\n{"FollowId":"abc-123","Position":{"Latitude":45.7,"Longitude":4.8}}\0');
    assert.equal(messages[0].Position.Latitude, 45.7);
    assert.equal(types[0], "PositionUpdated");
    arreter();
    assert.match(socket.envois.at(-1), /^DISCONNECT\n/);
});

test("se reconnecte après une coupure et s'arrête définitivement à la fermeture", () => {
    const minuteries = [];
    globalThis.window = {
        setTimeout: (callback, delai) => {
            minuteries.push({ callback, delai });
            return minuteries.length;
        },
        clearTimeout: () => {}
    };
    let coupures = 0;
    const arreter = ecouterSuivi("abc-123", { deconnexion: () => coupures++ });
    FausseWebSocket.instances.at(-1).close();
    assert.equal(coupures, 1);
    assert.equal(minuteries[0].delai, 2_000);
    minuteries[0].callback();
    const reconnexion = FausseWebSocket.instances.at(-1);
    arreter();
    assert.equal(reconnexion.readyState, 3);
    assert.equal(minuteries.length, 1);
});

test("évite aussi les cookies si le site est ouvert sur 127.0.0.1", () => {
    globalThis.location = { protocol: "http:", hostname: "127.0.0.1" };
    globalThis.window = { setTimeout, clearTimeout };
    const arreter = ecouterSuivi("abc-123", {});
    assert.equal(FausseWebSocket.instances.at(-1).url, "ws://localhost:61614/stomp");
    arreter();
});
