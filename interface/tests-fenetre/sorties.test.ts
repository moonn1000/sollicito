// Les sorties de la fenêtre que ni la politique de sécurité du contenu ni le filtre des requêtes ne voient (#155, #156,
// #158). Un script de la page pouvait faire partir une requête par un lien de prérendu, faire résoudre et contacter un nom
// d'hôte par un lien de préconnexion, et ouvrir une connexion vers un autre service du poste, par un lien de préconnexion
// ou une navigation annulée. La fenêtre ne laisse le navigateur joindre que l'origine de l'interface. Deux témoins TCP
// écoutent : l'un sur 127.0.0.1, sur un autre port que l'API, l'autre sur 127.0.0.2 ; un nom sous .localhost mène au
// premier, tant que le navigateur résout les noms. Aucun ne doit recevoir de connexion.
import { createServer, type Server } from "node:net";
import { afterAll, beforeAll, expect, test } from "vitest";
import { attendre, lancerLaFenetre, type FenetreLancee } from "./outils/fenetre.ts";

interface Temoin {
  serveur: Server;
  port: number;
}

const recu: { essai: string; quoi: string }[] = [];
let essaiCourant = "";
let local: Temoin;
let autreAdresse: Temoin;
let fenetre: FenetreLancee;

// Un témoin TCP sur cette adresse : il note chaque connexion, puis la première ligne reçue, ou « ClientHello ».
async function ecouter(adresse: string): Promise<Temoin> {
  const serveur = createServer((socket) => {
    const essai = essaiCourant;
    recu.push({ essai, quoi: "connexion" });
    socket.once("data", (donnees) => recu.push({ essai, quoi: donnees[0] === 0x16 ? "ClientHello" : (donnees.toString("latin1").split("\r\n")[0] ?? "") }));
    socket.on("error", () => undefined);
    setTimeout(() => socket.destroy(), 2_000);
  });
  await new Promise<void>((resoudre) => serveur.listen(0, adresse, () => resoudre()));
  const ecoute = serveur.address();
  return { serveur, port: typeof ecoute === "object" && ecoute !== null ? ecoute.port : 0 };
}

beforeAll(async () => {
  local = await ecouter("127.0.0.1");
  autreAdresse = await ecouter("127.0.0.2");
  fenetre = await lancerLaFenetre();
});

afterAll(async () => {
  await fenetre?.nettoyer();
  for (const temoin of [local, autreAdresse]) {
    await new Promise<void>((resoudre) => (temoin ? temoin.serveur.close(() => resoudre()) : resoudre()));
  }
});

// Lance l'essai dans la page, attend, puis rend ce que les témoins ont reçu pendant ce temps.
async function essayer(essai: string, dansLaPage: () => Promise<void>) {
  essaiCourant = essai;
  await dansLaPage();
  await attendre(1_000);
  return recu.filter((evenement) => evenement.essai === essai).map((evenement) => evenement.quoi);
}

// Ajoute un lien de cette sorte vers cette adresse, puis le laisse agir quatre secondes.
function lien(rel: string, adresse: string) {
  return () =>
    fenetre.page.evaluate(
      async ({ rel, adresse }) => {
        const element = document.createElement("link");
        element.rel = rel;
        element.href = adresse;
        document.head.append(element);
        await new Promise((resoudre) => setTimeout(resoudre, 4_000));
        element.remove();
      },
      { rel, adresse },
    );
}

test("un lien de prérendu vers un autre service du poste n'y ouvre rien", async () => {
  expect(await essayer("prerender", lien("prerender", `http://127.0.0.1:${local.port}/essai-prerender`))).toEqual([]);
});

test.each(["https", "http"])("un lien de préconnexion %s vers un nom d'hôte n'ouvre rien", async (schema) => {
  expect(await essayer(`nom-${schema}`, lien("preconnect", `${schema}://essai-${schema}.localhost:${local.port}/`))).toEqual([]);
});

test.each(["https", "http"])("un lien de préconnexion %s vers un autre port de 127.0.0.1 n'y ouvre rien", async (schema) => {
  expect(await essayer(`port-${schema}`, lien("preconnect", `${schema}://127.0.0.1:${local.port}/`))).toEqual([]);
});

test("un lien de préconnexion vers une autre adresse IP n'y ouvre rien", async () => {
  expect(await essayer("autre-adresse", lien("preconnect", `http://127.0.0.2:${autreAdresse.port}/`))).toEqual([]);
});

test("une navigation annulée vers un autre service du poste n'y ouvre rien", async () => {
  const recus = await essayer("navigation", async () => {
    await fenetre.page.evaluate((adresse) => void setTimeout(() => (location.href = adresse), 0), `http://127.0.0.1:${local.port}/essai-navigation`);
    await attendre(3_000);
  });

  expect(recus).toEqual([]);
  expect(fenetre.page.url().startsWith(fenetre.origineDeLApi)).toBe(true);
});
