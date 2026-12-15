import { useEffect, useRef, useState, type FormEvent } from "react";
import type { ClientDeLApi, ReglageDuDelai } from "../api/clientDeLApi.ts";
import { Champ, sansLeChamp } from "../formulaires/Champ.tsx";
import { DELAI_MAXIMUM, DELAI_MINIMUM } from "./affichage.ts";

type Chargement = { etape: "chargement" } | { etape: "pret"; reglage: ReglageDuDelai } | { etape: "echec" };

const DELAI_HORS_BORNES = "Le délai d'une relance compte de 1 à 365 jours.";

const NOTIFICATION_NON_ENREGISTREE =
  "Le réglage de la notification n'a pas pu être enregistré. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.";

/**
 * La section « Relances » de l'écran des réglages (#14, ADR-0011) : le délai par défaut d'une relance, en jours depuis
 * l'envoi, gardé dans les réglages de l'application, hors de la base. Il ne sert qu'aux relances planifiées ensuite.
 * Puis la notification d'une relance échue (#31, ADR-0023), une case enregistrée dès qu'on la coche ou la décoche ;
 * pendant l'envoi, la case attend, et après un échec elle revient à la valeur enregistrée.
 * Un réglage enregistré qui ne se relit pas, ou un fichier des réglages illisible, se dit à l'écran.
 */
export function SectionDesRelances({
  client,
  reecritures = 0,
}: {
  client: ClientDeLApi;
  /** Le nombre de réécritures de reglages.json depuis l'ouverture de l'écran : à chacune, la section relit le délai. */
  reecritures?: number;
}) {
  const [chargement, setChargement] = useState<Chargement>({ etape: "chargement" });
  const [delai, setDelai] = useState("");
  const [refus, setRefus] = useState<{ delai?: string[] }>({});
  const [envoi, setEnvoi] = useState<"pret" | "en-cours" | "echec">("pret");
  const [message, setMessage] = useState<{ sorte: "annonce" | "alerte"; texte: string }>();
  const champ = useRef<HTMLInputElement>(null);
  const envoiEnCours = useRef(false);
  const affichee = useRef(true);
  // Le dernier délai lu ou enregistré : une relecture ne remplace pas un délai saisi depuis.
  const delaiLu = useRef("");
  // La case de la notification : la valeur demandée pendant son envoi, sinon celle enregistrée.
  const [notificationDemandee, setNotificationDemandee] = useState<boolean>();
  const [messageDeLaNotification, setMessageDeLaNotification] = useState<{ sorte: "annonce" | "alerte"; texte: string }>();
  const notificationEnCours = useRef(false);

  function adopter(reglage: ReglageDuDelai) {
    const avant = delaiLu.current;
    const lu = String(reglage.delaiParDefaut);
    delaiLu.current = lu;
    setChargement({ etape: "pret", reglage });
    setDelai((saisi) => (saisi === avant ? lu : saisi));
  }

  useEffect(() => {
    affichee.current = true;
    client.lireLeReglageDesRelances().then(
      (reglage) => {
        if (affichee.current) {
          adopter(reglage);
        }
      },
      () => {
        if (affichee.current) {
          setChargement({ etape: "echec" });
        }
      },
    );
    return () => {
      affichee.current = false;
    };
  }, [client]);

  useEffect(() => {
    if (reecritures === 0) {
      return;
    }

    client.lireLeReglageDesRelances().then(
      (reglage) => {
        if (affichee.current) {
          // Un refus d'écriture sur le fichier d'avant ne vaut plus, pour le délai comme pour la notification.
          setMessage(undefined);
          setMessageDeLaNotification(undefined);
          adopter(reglage);
        }
      },
      () => {
        // La section garde ce qu'elle montrait.
      },
    );
  }, [reecritures]);

  async function enregistrer(evenement: FormEvent) {
    evenement.preventDefault();
    // Un ref, et non l'état : deux clics dans le même rendu n'envoient qu'une fois.
    if (envoiEnCours.current) {
      return;
    }

    setMessage(undefined);
    const jours = /^\d{1,3}$/u.test(delai.trim()) ? Number(delai.trim()) : Number.NaN;
    if (!(Number.isInteger(jours) && jours >= DELAI_MINIMUM && jours <= DELAI_MAXIMUM)) {
      setRefus({ delai: [DELAI_HORS_BORNES] });
      champ.current?.focus();
      return;
    }

    envoiEnCours.current = true;
    setEnvoi("en-cours");
    try {
      const resultat = await client.changerLeDelaiParDefaut(jours);
      if (!affichee.current) {
        return;
      }

      setEnvoi("pret");
      if (resultat.issue === "change") {
        delaiLu.current = String(resultat.reglage.delaiParDefaut);
        setChargement({ etape: "pret", reglage: resultat.reglage });
        setDelai(delaiLu.current);
        setMessage({ sorte: "annonce", texte: `Délai par défaut enregistré : ${resultat.reglage.delaiParDefaut} jours.` });
      } else if (resultat.issue === "refuse") {
        setRefus({ delai: resultat.refus });
        champ.current?.focus();
      } else {
        setMessage({ sorte: "alerte", texte: resultat.motif });
      }
    } catch {
      if (affichee.current) {
        setEnvoi("echec");
      }
    } finally {
      envoiEnCours.current = false;
    }
  }

  async function changerLaNotification(activee: boolean) {
    if (notificationEnCours.current) {
      return;
    }

    notificationEnCours.current = true;
    setNotificationDemandee(activee);
    setMessageDeLaNotification(undefined);
    try {
      const resultat = await client.changerLaNotification(activee);
      if (!affichee.current) {
        return;
      }

      if (resultat.issue === "change") {
        adopter(resultat.reglage);
        setMessageDeLaNotification({
          sorte: "annonce",
          texte: resultat.reglage.notificationsActivees ? "Notification des relances activée." : "Notification des relances coupée.",
        });
      } else {
        setMessageDeLaNotification({ sorte: "alerte", texte: resultat.motif });
      }
    } catch {
      if (affichee.current) {
        setMessageDeLaNotification({ sorte: "alerte", texte: NOTIFICATION_NON_ENREGISTREE });
      }
    } finally {
      notificationEnCours.current = false;
      if (affichee.current) {
        setNotificationDemandee(undefined);
      }
    }
  }

  return (
    <section className="sauvegardes" aria-labelledby="titre-des-relances-reglees">
      <h3 id="titre-des-relances-reglees">Relances</h3>
      {chargement.etape === "chargement" && <p>Chargement du réglage…</p>}
      {chargement.etape === "echec" && (
        <p className="alerte" role="alert">
          Les réglages des relances n'ont pas pu être lus. Fermez Sollicito, puis relancez-le.
        </p>
      )}
      {chargement.etape === "pret" && (
        <>
          {!chargement.reglage.fichierLisible && (
            <p className="alerte" role="alert">
              Les réglages n'ont pas pu être relus : le délai d'usine de 7 jours s'applique et la notification est activée. Choisissez
              de nouveau le dossier des sauvegardes, qui les réécrit, puis réglez le délai et la notification.
            </p>
          )}
          {chargement.reglage.fichierLisible && !chargement.reglage.delaiLisible && (
            <p className="alerte" role="alert">
              Le délai enregistré n'a pas pu être relu : le délai d'usine de 7 jours s'applique, jusqu'à ce que vous en enregistriez un.
            </p>
          )}
          <form className="saisie" noValidate onSubmit={(evenement) => void enregistrer(evenement)}>
            <Champ
              id="delai-par-defaut"
              libelle="Délai par défaut d'une relance, en jours depuis l'envoi"
              aide="De 1 à 365 jours. Il ne change pas les relances déjà planifiées."
              refus={refus.delai}
            >
              {(attributs) => (
                <input
                  {...attributs}
                  ref={champ}
                  type="number"
                  inputMode="numeric"
                  min={DELAI_MINIMUM}
                  max={DELAI_MAXIMUM}
                  value={delai}
                  onChange={(evenement) => {
                    setDelai(evenement.target.value);
                    setRefus((avant) => sansLeChamp(avant, "delai"));
                  }}
                />
              )}
            </Champ>
            <div className="actions">
              <button type="submit" disabled={envoi === "en-cours"}>
                {envoi === "en-cours" ? "Enregistrement…" : "Enregistrer le délai"}
              </button>
            </div>
            {envoi === "echec" && (
              <p className="alerte" role="alert">
                Le délai n'a pas pu être enregistré. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.
              </p>
            )}
            {message?.sorte === "annonce" && (
              <p className="annonce" role="status">
                {message.texte}
              </p>
            )}
            {message?.sorte === "alerte" && (
              <p className="alerte" role="alert">
                {message.texte}
              </p>
            )}
          </form>
          {chargement.reglage.fichierLisible && !chargement.reglage.notificationsLisibles && (
            <p className="alerte" role="alert">
              Le réglage de la notification n'a pas pu être relu : elle est activée.
            </p>
          )}
          <div className="saisie">
            <p>
              <label>
                <input
                  type="checkbox"
                  checked={notificationDemandee ?? chargement.reglage.notificationsActivees}
                  disabled={notificationDemandee !== undefined}
                  aria-describedby="notification-des-relances-aide"
                  onChange={(evenement) => void changerLaNotification(evenement.target.checked)}
                />{" "}
                Prévenir par une notification de Windows quand une relance est échue
              </label>
            </p>
            <p className="aide" id="notification-des-relances-aide">
              Tant que Sollicito est ouvert, une fois par jour au plus, quand le jour change. La notification ne donne que le nombre
              de relances échues, sans nom de poste, d'entreprise ni de contact.
            </p>
            {messageDeLaNotification?.sorte === "annonce" && (
              <p className="annonce" role="status">
                {messageDeLaNotification.texte}
              </p>
            )}
            {messageDeLaNotification?.sorte === "alerte" && (
              <p className="alerte" role="alert">
                {messageDeLaNotification.texte}
              </p>
            )}
          </div>
        </>
      )}
    </section>
  );
}
