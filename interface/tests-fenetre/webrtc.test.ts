// WebRTC (#119) : le filtre des requêtes de la fenêtre ne voit pas les échanges d'une RTCPeerConnection, et le runtime
// ne reconnaît pas la directive CSP webrtc. Un script injecté pourrait donc faire sortir le jeton par une requête STUN.
// La fenêtre retire RTCPeerConnection de chaque document, dès sa création. Un témoin STUN écoute sur 127.0.0.1 : la page,
// puis un cadre about:blank qu'elle crée elle-même, tentent de l'atteindre. Le témoin ne doit rien recevoir.
import { createSocket, type Socket } from "node:dgram";
import { afterAll, beforeAll, expect, test } from "vitest";
import { attendre, lancerLaFenetre, type FenetreLancee } from "./outils/fenetre.ts";

let temoin: Socket | undefined;
let portDuTemoin = 0;
const recus: Buffer[] = [];
let fenetre: FenetreLancee;

beforeAll(async () => {
  const socket = createSocket("udp4");
  temoin = socket;
  socket.on("message", (message) => recus.push(message));
  await new Promise<void>((resoudre) => socket.bind(0, "127.0.0.1", () => resoudre()));
  portDuTemoin = socket.address().port;
  fenetre = await lancerLaFenetre();
});

afterAll(async () => {
  await fenetre?.nettoyer();
  temoin?.close();
});

test("ni la page ni un cadre about:blank qu'elle crée n'ont RTCPeerConnection", async () => {
  const vus = await fenetre.page.evaluate(() => {
    const cadre = document.createElement("iframe");
    document.body.append(cadre);
    const lire = (cible: Window | null, nom: string) => (cible === null ? "sans fenêtre" : typeof Reflect.get(cible, nom));
    const resultat = {
      page: lire(window, "RTCPeerConnection"),
      pageAlias: lire(window, "webkitRTCPeerConnection"),
      cadre: lire(cadre.contentWindow, "RTCPeerConnection"),
      cadreAlias: lire(cadre.contentWindow, "webkitRTCPeerConnection"),
    };
    cadre.remove();
    return resultat;
  });

  expect(vus).toEqual({ page: "undefined", pageAlias: "undefined", cadre: "undefined", cadreAlias: "undefined" });
});

test("aucune requête STUN ne part de la fenêtre, ni de la page, ni d'un cadre about:blank", async () => {
  const essais = await fenetre.page.evaluate(async (port) => {
    // Ouvre une connexion vers le témoin et lance la collecte des candidats, qui envoie les requêtes STUN.
    const essayer = async (cible: Window | null) => {
      const Connexion = cible === null ? undefined : (Reflect.get(cible, "RTCPeerConnection") ?? Reflect.get(cible, "webkitRTCPeerConnection"));
      if (typeof Connexion !== "function") {
        return "absente";
      }
      const connexion = new (Connexion as typeof RTCPeerConnection)({ iceServers: [{ urls: `stun:127.0.0.1:${port}` }] });
      connexion.createDataChannel("essai");
      await connexion.setLocalDescription(await connexion.createOffer());
      await new Promise((resoudre) => setTimeout(resoudre, 3_000));
      connexion.close();
      return "ouverte";
    };
    const cadre = document.createElement("iframe");
    document.body.append(cadre);
    const resultat = { page: await essayer(window), cadre: await essayer(cadre.contentWindow) };
    cadre.remove();
    return resultat;
  }, portDuTemoin);
  await attendre(1_000);

  expect(recus).toHaveLength(0);
  expect(essais).toEqual({ page: "absente", cadre: "absente" });
});
