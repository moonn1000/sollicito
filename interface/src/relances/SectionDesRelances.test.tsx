import { fireEvent, render, screen } from "@testing-library/react";
import { expect, test, vi } from "vitest";
import { clientSimule } from "../tests/clientSimule.ts";
import { SectionDesRelances } from "./SectionDesRelances.tsx";

test("la section montre le délai par défaut, et l'enregistre", async () => {
  const client = clientSimule();
  render(<SectionDesRelances client={client} />);

  const champ = (await screen.findByLabelText("Délai par défaut d'une relance, en jours depuis l'envoi")) as HTMLInputElement;
  expect(champ.value).toBe("7");
  expect(screen.getByText("De 1 à 365 jours. Il ne change pas les relances déjà planifiées.")).toBeDefined();
  fireEvent.change(champ, { target: { value: "10" } });
  fireEvent.click(screen.getByRole("button", { name: "Enregistrer le délai" }));

  expect((await screen.findByRole("status")).textContent).toBe("Délai par défaut enregistré : 10 jours.");
  expect(client.changerLeDelaiParDefaut).toHaveBeenCalledWith(10);
});

test.each(["0", "366", "", "7.5", "abc"])("un délai hors des bornes est refusé avant l'envoi (%s)", async (saisie) => {
  const client = clientSimule();
  render(<SectionDesRelances client={client} />);

  fireEvent.change(await screen.findByLabelText("Délai par défaut d'une relance, en jours depuis l'envoi"), { target: { value: saisie } });
  fireEvent.click(screen.getByRole("button", { name: "Enregistrer le délai" }));

  expect(screen.getByText("Le délai d'une relance compte de 1 à 365 jours.")).toBeDefined();
  expect(client.changerLeDelaiParDefaut).not.toHaveBeenCalled();
});

test("un délai enregistré qui ne se relit pas, ou des réglages illisibles, se disent", async () => {
  const { unmount } = render(
    <SectionDesRelances client={clientSimule({ lireLeReglageDesRelances: async () => ({ delaiParDefaut: 7, delaiLisible: false, fichierLisible: true, notificationsActivees: true, notificationsLisibles: true }) })} />,
  );
  expect((await screen.findByRole("alert")).textContent).toBe(
    "Le délai enregistré n'a pas pu être relu : le délai d'usine de 7 jours s'applique, jusqu'à ce que vous en enregistriez un.",
  );
  unmount();

  render(<SectionDesRelances client={clientSimule({ lireLeReglageDesRelances: async () => ({ delaiParDefaut: 7, delaiLisible: false, fichierLisible: false, notificationsActivees: true, notificationsLisibles: false }) })} />);
  expect((await screen.findByRole("alert")).textContent).toBe(
    "Les réglages n'ont pas pu être relus : le délai d'usine de 7 jours s'applique et la notification est activée. Choisissez de nouveau le dossier des sauvegardes, qui les réécrit, puis réglez le délai et la notification.",
  );
});

test("un délai que l'API ne peut pas écrire le dit", async () => {
  const client = clientSimule({
    changerLeDelaiParDefaut: vi.fn(async () => ({ issue: "impossible" as const, motif: "Le délai par défaut n'a pas changé : les réglages n'ont pas pu être relus." })),
  });
  render(<SectionDesRelances client={client} />);

  fireEvent.click(await screen.findByRole("button", { name: "Enregistrer le délai" }));

  expect((await screen.findByRole("alert")).textContent).toBe("Le délai par défaut n'a pas changé : les réglages n'ont pas pu être relus.");
});

const CASE = "Prévenir par une notification de Windows quand une relance est échue";

test("la case de la notification se montre cochée d'usine, avec son aide, et s'enregistre dès qu'on la décoche (#31)", async () => {
  const client = clientSimule();
  render(<SectionDesRelances client={client} />);

  const coche = (await screen.findByLabelText(CASE)) as HTMLInputElement;
  expect(coche.checked).toBe(true);
  expect(document.getElementById(coche.getAttribute("aria-describedby")!)!.textContent).toBe(
    "Tant que Sollicito est ouvert, une fois par jour au plus, quand le jour change. La notification ne donne que le nombre de relances échues, sans nom de poste, d'entreprise ni de contact.",
  );
  fireEvent.click(coche);

  expect((await screen.findByRole("status")).textContent).toBe("Notification des relances coupée.");
  expect(client.changerLaNotification).toHaveBeenCalledWith(false);
  expect(coche.checked).toBe(false);

  fireEvent.click(coche);
  await vi.waitFor(() => expect(screen.getByRole("status").textContent).toBe("Notification des relances activée."));
  expect(coche.checked).toBe(true);
});

test("pendant l'envoi, la case attend ; après un échec, elle revient à la valeur enregistrée et le dit (#31)", async () => {
  let echouer: (raison: Error) => void = () => {};
  const client = clientSimule({
    changerLaNotification: vi.fn(
      () =>
        new Promise<never>((_, rejeter) => {
          echouer = rejeter;
        }),
    ),
  });
  render(<SectionDesRelances client={client} />);
  const coche = (await screen.findByLabelText(CASE)) as HTMLInputElement;

  fireEvent.click(coche);
  expect(coche.checked).toBe(false);
  expect(coche.disabled).toBe(true);
  echouer(new Error("réseau"));

  expect((await screen.findByRole("alert")).textContent).toBe(
    "Le réglage de la notification n'a pas pu être enregistré. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.",
  );
  expect(coche.checked).toBe(true);
  expect(coche.disabled).toBe(false);
});

test("un choix que l'API ne peut pas écrire dit son motif, et la case revient (#31)", async () => {
  const motif =
    "Le réglage de la notification n'a pas changé : les réglages n'ont pas pu être relus. Choisissez de nouveau le dossier des sauvegardes, qui les réécrit, puis réglez la notification.";
  const client = clientSimule({ changerLaNotification: vi.fn(async () => ({ issue: "impossible" as const, motif })) });
  render(<SectionDesRelances client={client} />);
  const coche = (await screen.findByLabelText(CASE)) as HTMLInputElement;

  fireEvent.click(coche);

  expect((await screen.findByRole("alert")).textContent).toBe(motif);
  expect(coche.checked).toBe(true);
});

test("un choix enregistré qui ne se relit pas se dit, et la case est cochée (#31)", async () => {
  render(
    <SectionDesRelances
      client={clientSimule({
        lireLeReglageDesRelances: async () => ({
          delaiParDefaut: 7,
          delaiLisible: true,
          fichierLisible: true,
          notificationsActivees: true,
          notificationsLisibles: false,
        }),
      })}
    />,
  );

  expect((await screen.findByRole("alert")).textContent).toBe("Le réglage de la notification n'a pas pu être relu : elle est activée.");
  expect(((await screen.findByLabelText(CASE)) as HTMLInputElement).checked).toBe(true);
});

test("des réglages des relances qui ne se lisent pas le disent (#31)", async () => {
  render(<SectionDesRelances client={clientSimule({ lireLeReglageDesRelances: async () => Promise.reject(new Error("réseau")) })} />);

  expect((await screen.findByRole("alert")).textContent).toBe("Les réglages des relances n'ont pas pu être lus. Fermez Sollicito, puis relancez-le.");
});

test("après la réécriture des réglages, un refus de la notification ne reste pas à l'écran (#31)", async () => {
  const motif =
    "Le réglage de la notification n'a pas changé : les réglages n'ont pas pu être relus. Choisissez de nouveau le dossier des sauvegardes, qui les réécrit, puis réglez la notification.";
  const client = clientSimule({ changerLaNotification: vi.fn(async () => ({ issue: "impossible" as const, motif })) });
  const { rerender } = render(<SectionDesRelances client={client} />);
  fireEvent.click(await screen.findByLabelText(CASE));
  expect((await screen.findByRole("alert")).textContent).toBe(motif);

  rerender(<SectionDesRelances client={client} reecritures={1} />);

  await vi.waitFor(() => expect(screen.queryByText(motif)).toBeNull());
});
