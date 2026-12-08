// Les liens de prérendu et de préconnexion (#155, #156) : un script de la page qui ajoutait un <link rel="prerender">
// vers une autre origine faisait partir une requête vers elle, et un <link rel="preconnect"> vers un nom d'hôte faisait
// résoudre et contacter ce nom, sans que ni la politique de sécurité du contenu ni le filtre des requêtes de la fenêtre ne
// les retiennent. Un témoin TCP écoute sur 127.0.0.1, sur un autre port que l'API, donc une autre origine ; un nom sous
// .localhost y mène, tant que le navigateur résout les noms. Le prérendu n'y ouvre plus rien, ni une préconnexion vers un
// nom. Une préconnexion vers l'adresse IP du témoin y ouvre encore une connexion, sans requête : c'est une limite écrite
// dans le modèle de menaces, que le dernier test garde.
import { createServer, type Server } from "node:net";
import { afterAll, beforeAll, expect, test } from "vitest";
import { attendre, lancerLaFenetre, type FenetreLancee } from "./outils/fenetre.ts";

let temoin: Server | undefined;
let portDuTemoin = 0;
const recu: { essai: string; quoi: string }[] = [];
let essaiCourant = "";
let fenetre: FenetreLancee;

beforeAll(async () => {
  const serveur = createServer((socket) => {
    const essai = essaiCourant;
    recu.push({ essai, quoi: "connexion" });
    socket.once("data", (donnees) => recu.push({ essai, quoi: donnees[0] === 0x16 ? "ClientHello" : (donnees.toString("latin1").split("\r\n")[0] ?? "") }));
    socket.on("error", () => undefined);
    setTimeout(() => socket.destroy(), 2_000);
  });
  temoin = serveur;
  await new Promise<void>((resoudre) => serveur.listen(0, "127.0.0.1", () => resoudre()));
  const adresse = serveur.address();
  portDuTemoin = typeof adresse === "object" && adresse !== null ? adresse.port : 0;
  fenetre = await lancerLaFenetre();
});

afterAll(async () => {
  await fenetre?.nettoyer();
  await new Promise<void>((resoudre) => (temoin ? temoin.close(() => resoudre()) : resoudre()));
});

// Ajoute un lien de cette sorte vers cette adresse, attend, puis rend ce que le témoin a reçu pendant ce temps.
async function essayer(essai: string, rel: string, adresse: string) {
  essaiCourant = essai;
  await fenetre.page.evaluate(
    async ({ rel, adresse }) => {
      const lien = document.createElement("link");
      lien.rel = rel;
      lien.href = adresse;
      document.head.append(lien);
      await new Promise((resoudre) => setTimeout(resoudre, 4_000));
      lien.remove();
    },
    { rel, adresse },
  );
  await attendre(1_000);
  return recu.filter((evenement) => evenement.essai === essai).map((evenement) => evenement.quoi);
}

test("un lien de prérendu vers une autre origine n'y ouvre rien", async () => {
  expect(await essayer("prerender", "prerender", `http://127.0.0.1:${portDuTemoin}/essai-prerender`)).toEqual([]);
});

test.each(["https", "http"])("un lien de préconnexion %s vers un nom d'hôte n'ouvre rien", async (schema) => {
  const nom = `essai-${schema}.localhost`;
  expect(await essayer(`nom-${schema}`, "preconnect", `${schema}://${nom}:${portDuTemoin}/`)).toEqual([]);
});

test("un lien de préconnexion vers une adresse IP d'une autre origine n'y envoie aucune requête", async () => {
  const recus = await essayer("ip", "preconnect", `http://127.0.0.1:${portDuTemoin}/essai-preconnect`);

  expect(recus.filter((quoi) => quoi !== "connexion")).toEqual([]);
});
