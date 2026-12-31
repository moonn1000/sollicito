import { useEffect, useRef, useState, type ReactNode, type RefObject } from "react";
import {
  estIntrouvable,
  type ClientDeLApi,
  type ContactConnu,
  type EtapeLue,
  type EvenementDeLHistorique,
  type FicheDUneCandidature as Fiche,
  type ResultatDUneAction,
  type StatutDeCandidature,
} from "../api/clientDeLApi.ts";
import type { IssueDuBrouillon } from "../hote/canalDeLHote.ts";
import { ContactsDeLEntreprise } from "../relances/ContactsDeLEntreprise.tsx";
import { Icone } from "../miseEnPage/Icone.tsx";
import { SuiviDesRelances } from "../relances/SuiviDesRelances.tsx";
import { afficherLInstant, decrireLEvenement, heureSaisieDe, LIBELLES_DES_STATUTS, LIBELLES_DES_TYPES_D_ETAPE } from "./affichage.ts";
import { EtiquetteDeStatut } from "./EtiquetteDeStatut.tsx";
import { FormulaireDUneEtape, type ReponseALEtape } from "./FormulaireDUneEtape.tsx";
import { NoterUneEtape } from "./NoterUneEtape.tsx";

type Chargement = { etape: "chargement" } | { etape: "prete"; fiche: Fiche } | { etape: "introuvable" } | { etape: "echec" };

/** Ce que dit la fiche après une action : une annonce, ou une alerte. */
type Message = { sorte: "annonce" | "alerte"; texte: string };

const REESSAYER = "Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.";

const PAS_RELUE = "La fiche n'a pas pu être relue : fermez Sollicito, puis relancez-le.";

/** La confirmation de la suppression : ouverte, ou fermée, après une annulation qui rend le focus au bouton. */
type Confirmation = "fermee" | "ouverte" | "annulee";

/**
 * La fiche d'une candidature (#12), ouverte depuis le tableau de bord : son résumé, son statut et les seuls passages
 * que le diagramme d'états permet, que l'API donne avec la fiche ; la correction du dernier changement ; une note
 * d'entretien ou d'échange ; l'historique, du plus ancien au plus récent. Elle mène à la modification de la
 * candidature, corrige une étape de l'historique, et supprime la candidature après une confirmation affichée dans
 * l'interface, jamais par une boîte du navigateur (#25). Elle planifie et suit la relance de la candidature, et tient les
 * contacts de son entreprise (#14). Faite depuis une offre, elle mène à cette offre (#38), qui reste quand on la
 * supprime. Les textes s'affichent comme du texte, jamais comme du HTML : React les échappe.
 */
export function FicheDUneCandidature({
  client,
  candidature,
  revenir,
  modifier,
  quandSupprimee,
  annonce,
  maintenant,
  ouvrirLeBrouillon,
  ouvrirLeBrouillonRelu,
  ouvrirLOffre,
}: {
  client: ClientDeLApi;
  candidature: number;
  /** Mène au tableau de bord. */
  revenir: () => void;
  /** Mène à l'écran de modification de la candidature. */
  modifier: () => void;
  /** Reçoit la fiche de la candidature que l'API vient de supprimer. */
  quandSupprimee: (fiche: Fiche) => void;
  /** Ce qui vient de se passer, par exemple une modification enregistrée ; jusqu'à la prochaine action. */
  annonce?: string;
  /** L'heure présente, qui remplit d'avance la date et l'heure d'une note. */
  maintenant?: () => Date;
  /** Demande à la fenêtre hôte d'ouvrir le brouillon d'une relance ; absent hors de la fenêtre (#14). */
  ouvrirLeBrouillon?: (relance: number) => Promise<IssueDuBrouillon>;
  /** Demande à la fenêtre hôte d'ouvrir le brouillon relu d'un premier jet ; absent hors de la fenêtre (#47). */
  ouvrirLeBrouillonRelu?: (relance: number) => Promise<IssueDuBrouillon>;
  /** Ouvre la fiche de l'offre d'où vient la candidature (#38). */
  ouvrirLOffre?: (offre: number) => void;
}) {
  const [chargement, setChargement] = useState<Chargement>({ etape: "chargement" });
  // Les contacts de l'entreprise de la candidature (#14), relus quand elle change d'entreprise.
  const [contacts, setContacts] = useState<{ entreprise: number; contacts: ContactConnu[] | "echec" }>();
  const [enCours, setEnCours] = useState(false);
  const [message, setMessage] = useState<Message>();
  const [annonceDeDepart, setAnnonceDeDepart] = useState(annonce);
  const [confirmation, setConfirmation] = useState<Confirmation>("fermee");
  const [suppression, setSuppression] = useState<"pret" | "en-cours" | "echec">("pret");
  // Compte les actions terminées : chacune ramène le focus sur le titre du statut, car le bouton cliqué a pu disparaître.
  const [actionsTerminees, setActionsTerminees] = useState(0);
  // L'étape dont le formulaire de correction est ouvert, et ce que dit l'historique après une correction.
  const [etapeEnCorrection, setEtapeEnCorrection] = useState<number>();
  const [annonceDeLHistorique, setAnnonceDeLHistorique] = useState<Message>();
  // Compte les corrections terminées : chacune ramène le focus sur le titre de l'historique.
  const [correctionsTerminees, setCorrectionsTerminees] = useState(0);
  // Une correction annulée rend le focus au bouton de son étape.
  const [correctionAnnulee, setCorrectionAnnulee] = useState<{ etape: number }>();
  const titre = useRef<HTMLHeadingElement>(null);
  const titreDuStatut = useRef<HTMLHeadingElement>(null);
  const titreDeLaConfirmation = useRef<HTMLHeadingElement>(null);
  const boutonSupprimer = useRef<HTMLButtonElement>(null);
  const titreDeLHistorique = useRef<HTMLHeadingElement>(null);
  const boutonsDeCorrection = useRef(new Map<number, HTMLButtonElement>());
  const enCoursDAction = useRef(false);
  const affichee = useRef(true);

  useEffect(() => {
    affichee.current = true;
    titre.current?.focus();
    return () => {
      affichee.current = false;
    };
  }, []);

  useEffect(() => {
    if (actionsTerminees > 0) {
      titreDuStatut.current?.focus();
    }
  }, [actionsTerminees]);

  useEffect(() => {
    if (correctionsTerminees > 0) {
      titreDeLHistorique.current?.focus();
    }
  }, [correctionsTerminees]);

  useEffect(() => {
    if (correctionAnnulee !== undefined) {
      boutonsDeCorrection.current.get(correctionAnnulee.etape)?.focus();
    }
  }, [correctionAnnulee]);

  // Ouverte, la confirmation prend le focus sur sa question ; annulée, elle le rend au bouton qui l'a ouverte.
  useEffect(() => {
    if (confirmation === "ouverte") {
      titreDeLaConfirmation.current?.focus();
    } else if (confirmation === "annulee") {
      boutonSupprimer.current?.focus();
    }
  }, [confirmation]);

  // Une fiche reçue ne remplace la fiche montrée que si elle n'est pas plus ancienne. L'historique se fait par ajouts
  // seulement, et la réponse la plus récente est celle qui porte le plus d'événements. Une note, un changement de statut
  // ou une correction ne se lancent plus ensemble (`prendreLaGarde`), mais les relances et la relecture passent aussi par
  // ici, hors de cette garde : leurs réponses peuvent arriver dans le désordre.
  const montrer = (recue: Fiche) =>
    setChargement((avant) =>
      avant.etape === "prete" && avant.fiche.historique.length > recue.historique.length ? avant : { etape: "prete", fiche: recue },
    );

  useEffect(() => {
    let active = true;
    client.lireLaFiche(candidature).then(
      (fiche) => {
        if (active) {
          setChargement({ etape: "prete", fiche });
        }
      },
      (erreur: unknown) => {
        if (active) {
          setChargement({ etape: estIntrouvable(erreur) ? "introuvable" : "echec" });
        }
      },
    );
    return () => {
      active = false;
    };
  }, [client, candidature]);

  // Une seule action à la fois sur la fiche : un changement de statut, la correction du dernier changement, une note, la
  // correction d'une étape, la suppression. Rend de quoi la lâcher, ou rien si une autre la tient : la fiche ne montre
  // alors qu'une réponse à la fois, et aucune n'arrive après la suppression (#85, point 5). Les relances et les contacts
  // gardent la leur.
  function prendreLaGarde(): (() => void) | undefined {
    if (enCoursDAction.current) {
      return undefined;
    }

    enCoursDAction.current = true;
    setEnCours(true);
    return () => {
      enCoursDAction.current = false;
      if (affichee.current) {
        setEnCours(false);
      }
    };
  }

  async function agir(faire: () => Promise<ResultatDUneAction>, annonce: (fiche: Fiche) => string, echec: string) {
    const lacher = prendreLaGarde();
    if (lacher === undefined) {
      return;
    }

    setMessage(undefined);
    setAnnonceDeDepart(undefined);
    setAnnonceDeLHistorique(undefined);
    // Une autre action ferme la confirmation de la suppression : elle portait sur la fiche d'avant.
    setConfirmation("fermee");
    try {
      const resultat = await faire();
      if (!affichee.current) {
        return;
      }

      if (resultat.faite) {
        montrer(resultat.fiche);
        setMessage({ sorte: "annonce", texte: annonce(resultat.fiche) });
      } else {
        // Refusée par l'API : la fiche montrée n'était plus à jour. On la relit, et le motif reste affiché.
        const relue = await relire();
        setMessage({ sorte: "alerte", texte: relue ? resultat.motif : `${resultat.motif} ${PAS_RELUE}` });
      }
    } catch (erreur) {
      if (!affichee.current) {
        return;
      }

      if (estIntrouvable(erreur)) {
        setChargement({ etape: "introuvable" });
      } else {
        setMessage({ sorte: "alerte", texte: `${echec} ${REESSAYER}` });
      }
    } finally {
      lacher();
      if (affichee.current) {
        setActionsTerminees((nombre) => nombre + 1);
      }
    }
  }

  // Relit la fiche ; rend faux si elle n'a pas pu être relue.
  async function relire(): Promise<boolean> {
    try {
      const fiche = await client.lireLaFiche(candidature);
      if (affichee.current) {
        montrer(fiche);
      }
      return true;
    } catch (erreur) {
      if (affichee.current && estIntrouvable(erreur)) {
        setChargement({ etape: "introuvable" });
      }
      return false;
    }
  }

  const changerLeStatut = (statut: StatutDeCandidature) =>
    agir(
      () => client.changerLeStatut(candidature, statut),
      (fiche) => `Statut changé : ${LIBELLES_DES_STATUTS[fiche.statut]}.`,
      "Le statut n'a pas pu être changé.",
    );

  const corriger = (changement: number) =>
    agir(
      () => client.corrigerLeDernierChangement(candidature, changement),
      (fiche) => `Dernier changement corrigé : retour à ${LIBELLES_DES_STATUTS[fiche.statut]}.`,
      "Le changement n'a pas pu être corrigé.",
    );

  const demanderLaSuppression = () => {
    setMessage(undefined);
    setAnnonceDeDepart(undefined);
    setAnnonceDeLHistorique(undefined);
    setEtapeEnCorrection(undefined);
    setSuppression("pret");
    setConfirmation("ouverte");
  };

  const annulerLaSuppression = () => {
    if (!enCoursDAction.current) {
      setConfirmation("annulee");
    }
  };

  // Supprime la candidature, une fois la suppression confirmée : la fiche passe la main au tableau de bord.
  async function supprimer(supprimee: Fiche) {
    const lacher = prendreLaGarde();
    if (lacher === undefined) {
      return;
    }

    setSuppression("en-cours");
    try {
      await client.supprimerUneCandidature(candidature);
      if (affichee.current) {
        quandSupprimee(supprimee);
      }
    } catch (erreur) {
      if (!affichee.current) {
        return;
      }

      if (estIntrouvable(erreur)) {
        setChargement({ etape: "introuvable" });
      } else {
        setSuppression("echec");
      }
    } finally {
      lacher();
    }
  }

  // Corrige l'étape : la correction s'ajoute à l'historique (#25). Refusée parce que l'étape n'est plus en vigueur,
  // la fiche est relue, et le motif reste affiché.
  const corrigerLEtape =
    (etape: EtapeLue) =>
    async (saisie: Parameters<ClientDeLApi["corrigerUneEtape"]>[2]): Promise<ReponseALEtape> => {
      const lacher = prendreLaGarde();
      if (lacher === undefined) {
        // Une autre action tient la fiche : le formulaire reste ouvert, rien ne part.
        return { acceptee: false, refus: {} };
      }

      setMessage(undefined);
      setAnnonceDeDepart(undefined);
      setAnnonceDeLHistorique(undefined);
      setConfirmation("fermee");
      try {
        const resultat = await client.corrigerUneEtape(candidature, etape.id, saisie);
        if (!affichee.current || resultat.issue === "refusee") {
          return resultat.issue === "refusee" ? { acceptee: false, refus: resultat.refus } : { acceptee: true };
        }

        if (resultat.issue === "faite") {
          montrer(resultat.fiche);
          setAnnonceDeLHistorique({ sorte: "annonce", texte: `Étape corrigée : ${LIBELLES_DES_TYPES_D_ETAPE[saisie.type]}.` });
        } else {
          const relue = await relire();
          setAnnonceDeLHistorique({ sorte: "alerte", texte: relue ? resultat.motif : `${resultat.motif} ${PAS_RELUE}` });
        }

        setEtapeEnCorrection(undefined);
        setCorrectionsTerminees((nombre) => nombre + 1);
        return { acceptee: true };
      } catch (erreur) {
        if (affichee.current && estIntrouvable(erreur)) {
          setChargement({ etape: "introuvable" });
          return { acceptee: true };
        }

        throw erreur;
      } finally {
        lacher();
      }
    };

  const fiche = chargement.etape === "prete" ? chargement.fiche : undefined;
  const correction = fiche?.correction ?? null;
  const entreprise = fiche?.entreprise.id;

  useEffect(() => {
    if (entreprise === undefined) {
      return undefined;
    }

    let actifs = true;
    client.listerLesContacts(entreprise).then(
      (lus) => {
        if (actifs) {
          setContacts({ entreprise, contacts: lus });
        }
      },
      () => {
        if (actifs) {
          setContacts({ entreprise, contacts: "echec" });
        }
      },
    );
    return () => {
      actifs = false;
    };
  }, [client, entreprise]);

  const contactsDeLEntreprise = contacts !== undefined && contacts.entreprise === entreprise ? contacts.contacts : undefined;

  return (
    <section aria-labelledby="titre-de-la-fiche" className="fiche">
      <div className="barre-de-la-fiche">
        <h2 id="titre-de-la-fiche" ref={titre} tabIndex={-1}>
          Fiche de la candidature
        </h2>
        {annonceDeDepart !== undefined && chargement.etape === "prete" && (
          <p className="annonce" role="status">
            {annonceDeDepart}
          </p>
        )}
        <button type="button" className="lien retour" disabled={suppression === "en-cours"} onClick={revenir}>
          <Icone nom="retour" />
          Revenir au tableau de bord
        </button>
      </div>
      {chargement.etape === "chargement" && <p>Chargement de la fiche…</p>}
      {chargement.etape === "introuvable" && (
        <p className="alerte" role="alert">
          Cette candidature n'existe pas, ou plus.
        </p>
      )}
      {chargement.etape === "echec" && (
        <p className="alerte" role="alert">
          La fiche n'a pas pu être chargée. Fermez Sollicito, puis relancez-le.
        </p>
      )}
      {fiche !== undefined && (
        <>
          <dl className="resume">
            <div>
              <dt>Entreprise</dt>
              <dd>{fiche.entreprise.nom}</dd>
            </div>
            <div className="poste-de-la-fiche">
              <dt>Poste</dt>
              <dd>{fiche.poste}</dd>
            </div>
            <div>
              <dt>Envoyée le</dt>
              <dd>
                <time dateTime={fiche.envoyeeLe}>{afficherLInstant(fiche.envoyeeLe)}</time>
              </dd>
            </div>
            <div>
              <dt>Statut</dt>
              <dd>
                <EtiquetteDeStatut statut={fiche.statut} />
              </dd>
            </div>
          </dl>
          <div className="actions-de-la-fiche">
            {fiche.offre !== null && ouvrirLOffre !== undefined && (
              <button type="button" className="secondaire" disabled={enCours} onClick={() => ouvrirLOffre(fiche.offre as number)}>
                Voir l'offre
              </button>
            )}
            <button type="button" className="secondaire" disabled={enCours} onClick={modifier}>
              Modifier la candidature
            </button>
            <button
              type="button"
              ref={boutonSupprimer}
              className="secondaire danger"
              disabled={enCours}
              aria-expanded={confirmation === "ouverte"}
              aria-controls={confirmation === "ouverte" ? "confirmation-de-la-suppression" : undefined}
              onClick={demanderLaSuppression}
            >
              Supprimer la candidature
            </button>
          </div>
          {confirmation === "ouverte" && (
            <section
              id="confirmation-de-la-suppression"
              className="confirmation"
              aria-labelledby="titre-de-la-suppression"
              aria-describedby="texte-de-la-suppression"
              onKeyDown={(evenement) => {
                if (evenement.key === "Escape") {
                  annulerLaSuppression();
                }
              }}
            >
              <h3 id="titre-de-la-suppression" ref={titreDeLaConfirmation} tabIndex={-1}>
                Supprimer cette candidature ?
              </h3>
              <p id="texte-de-la-suppression">
                La suppression est définitive : elle emporte tout l'historique de la candidature.
                {fiche.offre !== null && " L'offre reste enregistrée : elle pourra recevoir une nouvelle candidature."}
              </p>
              <div className="actions">
                <button type="button" className="danger" disabled={enCours} onClick={() => void supprimer(fiche)}>
                  {suppression === "en-cours" ? "Suppression…" : "Supprimer définitivement"}
                </button>
                <button type="button" className="secondaire" disabled={enCours} onClick={annulerLaSuppression}>
                  Annuler
                </button>
              </div>
              {suppression === "echec" && (
                <p className="alerte" role="alert">
                  La candidature n'a pas pu être supprimée. Réessayez ; si l'erreur revient, fermez Sollicito, puis
                  relancez-le.
                </p>
              )}
            </section>
          )}
          <div className="colonnes-de-la-fiche">
            <div>
              <section aria-labelledby="titre-du-statut">
                <h3 id="titre-du-statut" ref={titreDuStatut} tabIndex={-1}>
                  Faire avancer la candidature
                </h3>
                {fiche.passagesPermis.length > 0 ? (
                  <div className="passages" role="group" aria-labelledby="passages-titre">
                    <p id="passages-titre">Passer au statut :</p>
                    <ul>
                      {fiche.passagesPermis.map((statut) => (
                        <li key={statut}>
                          <button type="button" data-statut={statut} disabled={enCours} onClick={() => void changerLeStatut(statut)}>
                            {LIBELLES_DES_STATUTS[statut] ?? statut}
                          </button>
                        </li>
                      ))}
                    </ul>
                  </div>
                ) : (
                  <p>La candidature est close : son statut ne change plus.</p>
                )}
                {correction !== null && (
                  <div className="correction">
                    <button type="button" className="secondaire" disabled={enCours} onClick={() => void corriger(correction.changement)}>
                      Corriger le dernier changement : revenir à {LIBELLES_DES_STATUTS[correction.retourA]}
                    </button>
                    <p className="aide">Le changement corrigé reste dans l'historique, marqué comme corrigé.</p>
                  </div>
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
              </section>
              <SuiviDesRelances
                client={client}
                fiche={fiche}
                contacts={Array.isArray(contactsDeLEntreprise) ? contactsDeLEntreprise : undefined}
                ouvrirLeBrouillon={ouvrirLeBrouillon}
                ouvrirLeBrouillonRelu={ouvrirLeBrouillonRelu}
                montrer={(recue) => {
                  setMessage(undefined);
                  setAnnonceDeDepart(undefined);
                  setConfirmation("fermee");
                  montrer(recue);
                }}
                relire={relire}
              />
              <ContactsDeLEntreprise
                client={client}
                entreprise={fiche.entreprise}
                contacts={contactsDeLEntreprise}
                remplacer={(nouveaux) => setContacts({ entreprise: fiche.entreprise.id, contacts: nouveaux })}
                quandChanges={() => void relire()}
              />
              <NoterUneEtape
                client={client}
                candidature={candidature}
                maintenant={maintenant}
                autresActions={actionsTerminees + correctionsTerminees}
                prendreLaGarde={prendreLaGarde}
                occupe={enCours}
                quandNotee={(fiche) => {
                  setMessage(undefined);
                  setAnnonceDeDepart(undefined);
                  setAnnonceDeLHistorique(undefined);
                  setConfirmation("fermee");
                  montrer(fiche);
                }}
              />
            </div>
            <div className="colonne-laterale">
              <Historique
                envoyeeLe={fiche.envoyeeLe}
                evenements={fiche.historique}
                titre={titreDeLHistorique}
                annonce={annonceDeLHistorique}
                etapeEnCorrection={etapeEnCorrection}
                ouvrir={(etape) => {
                  setAnnonceDeLHistorique(undefined);
                  setConfirmation("fermee");
                  setEtapeEnCorrection(etape.id);
                }}
                enCours={enCours}
                boutonDeCorrection={(etape) => (bouton) => {
                  if (bouton === null) {
                    boutonsDeCorrection.current.delete(etape);
                  } else {
                    boutonsDeCorrection.current.set(etape, bouton);
                  }
                }}
                formulaireDeCorrection={(etape) => (
                  <FormulaireDUneEtape
                    prefixe={`correction-${etape.id}`}
                    depart={{ type: etape.type, survenuLe: heureSaisieDe(new Date(etape.survenuLe)), note: etape.note ?? "" }}
                    envoyer={corrigerLEtape(etape)}
                    occupe={enCours}
                    libelleDuBouton="Enregistrer la correction"
                    libelleEnCours="Enregistrement…"
                    messageDEchec={`La correction n'a pas pu être enregistrée. ${REESSAYER}`}
                    aide="La correction s'ajoute à l'historique, à sa date ; l'étape corrigée y reste, marquée comme corrigée."
                    annuler={() => {
                      setEtapeEnCorrection(undefined);
                      setCorrectionAnnulee({ etape: etape.id });
                    }}
                    premierChamp={(champ) => champ?.focus()}
                  />
                )}
              />
            </div>
          </div>
        </>
      )}
    </section>
  );
}

/**
 * L'historique, du plus ancien au plus récent, dans l'ordre que rend l'API. L'envoi s'y range à son instant, au premier
 * rang à égalité : l'historique en vigueur commence là, et seuls des événements corrigés peuvent le précéder (#25).
 * Chaque étape en vigueur se corrige : son formulaire s'ouvre à sa place ; une étape corrigée reste, marquée comme
 * corrigée.
 */
function Historique({
  envoyeeLe,
  evenements,
  titre,
  annonce,
  etapeEnCorrection,
  ouvrir,
  enCours,
  boutonDeCorrection,
  formulaireDeCorrection,
}: {
  envoyeeLe: string;
  evenements: EvenementDeLHistorique[];
  titre: RefObject<HTMLHeadingElement | null>;
  /** Ce qu'a donné la dernière correction : une annonce, ou une alerte. */
  annonce: Message | undefined;
  /** L'étape dont le formulaire de correction est ouvert. */
  etapeEnCorrection: number | undefined;
  ouvrir: (etape: EtapeLue) => void;
  /** Vrai pendant une autre action de la fiche : aucune correction ne s'ouvre alors. */
  enCours: boolean;
  boutonDeCorrection: (etape: number) => (bouton: HTMLButtonElement | null) => void;
  formulaireDeCorrection: (etape: EtapeLue) => ReactNode;
}) {
  // Le rang de l'envoi : avant le premier événement qui ne le précède pas.
  const rangDeLEnvoi = evenements.findIndex((evenement) => Date.parse(evenement.survenuLe) >= Date.parse(envoyeeLe));
  const avant = rangDeLEnvoi === -1 ? evenements : evenements.slice(0, rangDeLEnvoi);
  const apres = rangDeLEnvoi === -1 ? [] : evenements.slice(rangDeLEnvoi);
  const ligne = (evenement: EvenementDeLHistorique) => (
    <li key={evenement.id} className={evenement.sorte === "changementDeStatut" ? undefined : evenement.sorte === "etape" ? "etape" : "cloture"}>
      <time dateTime={evenement.survenuLe}>{afficherLInstant(evenement.survenuLe)}</time>
      <span>{decrireLEvenement(evenement)}</span>
      {evenement.sorte !== "clotureDeRelance" && evenement.estCorrige && (
        <span className="marque">{evenement.sorte === "etape" ? "corrigée" : "corrigé"}</span>
      )}
      {evenement.sorte === "etape" && evenement.note !== null && <p className="note">{evenement.note}</p>}
      {evenement.sorte === "etape" && !evenement.estCorrige && etapeEnCorrection !== evenement.id && (
        <button
          type="button"
          className="secondaire corriger"
          disabled={enCours}
          ref={boutonDeCorrection(evenement.id)}
          aria-label={`Corriger l'étape : ${decrireLEvenement(evenement)}, ${afficherLInstant(evenement.survenuLe)}`}
          onClick={() => ouvrir(evenement)}
        >
          Corriger
        </button>
      )}
      {evenement.sorte === "etape" && etapeEnCorrection === evenement.id && (
        <div className="correction-d-etape" role="group" aria-labelledby={`titre-de-la-correction-${evenement.id}`}>
          <p id={`titre-de-la-correction-${evenement.id}`}>
            Corriger l'étape : {decrireLEvenement(evenement)}, {afficherLInstant(evenement.survenuLe)}
          </p>
          {formulaireDeCorrection(evenement)}
        </div>
      )}
    </li>
  );

  return (
    <section aria-labelledby="titre-de-l-historique">
      <h3 id="titre-de-l-historique" ref={titre} tabIndex={-1}>
        Historique
      </h3>
      {annonce?.sorte === "annonce" && (
        <p className="annonce" role="status">
          {annonce.texte}
        </p>
      )}
      {annonce?.sorte === "alerte" && (
        <p className="alerte" role="alert">
          {annonce.texte}
        </p>
      )}
      <ol className="historique">
        {avant.map(ligne)}
        <li className="envoi">
          <time dateTime={envoyeeLe}>{afficherLInstant(envoyeeLe)}</time>
          <span>Candidature envoyée</span>
        </li>
        {apres.map(ligne)}
      </ol>
    </section>
  );
}
