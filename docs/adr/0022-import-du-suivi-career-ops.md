# ADR-0022 : import du suivi de career-ops : le tableau seul, quatre colonnes, des statuts rejoués par les passages permis, un doublon sur des champs déjà en base

- **Statut** : acceptée ; critères et décisions acceptés par le pilote le 2026-12-08 ; les textes de l'écran validés mot pour mot par le mainteneur le même jour, sauf trois, ajoutés en route, qui attendent sa validation
- **Date** : 2026-12-08
- **Précise** : [ADR-0001](0001-cadrage-architecture-v1.md), D10 (l'import, entrée non fiable : un format fermé pour schéma, des bornes, une copie de la base avant lui) ; [ADR-0004](0004-v1-resserree-paliers.md), « Ce qui attend la V2 » (la passerelle depuis career-ops, faite) ; [ADR-0005](0005-modele-de-domaine.md), « Dédoublonner les offres » (une règle de doublon pour les candidatures importées) et « Corriger un statut » (les passages rejoués à l'import) ; [ADR-0015](0015-import-csv-des-offres.md) (le transport, l'aperçu puis l'import, la transaction et la copie d'avant, repris tels quels pour un second fichier)

## Contexte

La story #64 fait entrer dans Sollicito le suivi de candidatures tenu dans career-ops, un outil libre de recherche d'emploi en ligne de commande, pour ne pas tout ressaisir. L'ADR-0004 la gardait pour la V2. Le format de career-ops n'était décrit nulle part dans le dépôt : il a été lu dans le code et la documentation de son dépôt public, au commit `5dbfba0` du 2026-10-30, jamais dans un vrai suivi.

- **Le suivi** est `data/applications.md`, un tableau Markdown dont l'en-tête est `| # | Date | Company | Role | Score | Status | PDF | Report | Notes |`, avec une colonne `Via` facultative après `Company`. career-ops lit les colonnes par leur nom, d'après une table d'une trentaine d'alias en plusieurs langues.
- **Une cellule** ne porte jamais `|` ni saut de ligne : l'écrivain de career-ops remplace un `|` par ` / `, sans échappement. `—` ou `-` marque une cellule vide, et `Company = ?` un employeur que le recruteur n'a pas encore nommé.
- **`Date`** est la date de la ligne, celle du rapport d'évaluation : pas forcément le jour de l'envoi. Les dates des changements de statut vivent dans un autre fichier, `status-log.tsv`.
- **Les statuts** sont fermés : `Evaluated`, `Applied`, `Responded`, `Assessment`, `Interview`, `Offer`, `Rejected`, `Discarded`, `SKIP`, `Hired`. Le champ en porte exactement un, casse libre, sans gras Markdown ; des alias espagnols et turcs existent. `Discarded` veut dire écartée par la personne ou offre close ; un script de career-ops y range aussi en bloc les candidatures restées sans réponse.
- **Le TSV** que #64 cite est un fichier d'attente (`batch/tracker-additions/*.tsv`), que career-ops fusionne lui-même dans `applications.md`.
- **Les relances** vivent dans un autre tableau, `data/follow-ups.md`.
- **Le domaine** exige ceci. Une candidature naît toujours Envoyée, avec un instant d'envoi jamais futur ni avant 2000. Elle ne change de statut que par les passages permis, chacun daté par l'horloge : une candidature saisie après coup prend ses statuts à la date de la saisie. Aucune règle de doublon n'existait pour les candidatures, ni aucun poste normalisé en base pour elles.
- **Aucune migration n'est nécessaire**, et l'export garde son format : aucune colonne neuve.

## Décision

### Le format lu : `applications.md` seul, fermé

La référence est [`docs/import-career-ops.md`](../import-career-ops.md) ; l'écran en reprend l'essentiel.

- **L'encodage** est celui de l'import CSV : UTF-8 décodé strictement, BOM facultatif, octet nul et BOM UTF-16 refusés. Les fins de ligne sont CRLF, LF ou CR.
- **Le tableau lu** est le premier dont l'en-tête nomme les quatre colonnes, chacune sous sa forme anglaise ou française : `Date` ; `Company` ou `Entreprise` ; `Role` ou `Rôle` ; `Status` ou `Statut`. Les noms se comparent après normalisation NFC, casse et blancs de bord libres, dans l'ordre qu'on veut, et les deux formes peuvent se mêler d'une colonne à l'autre. Une colonne écrite sous ses deux formes compte comme répétée. Aucun autre nom ne compte, ni les alias de career-ops. Le texte qui précède le tableau (le titre, une autre table) n'est pas lu.
- **La ligne qui suit l'en-tête** le sépare des lignes : autant de cellules que lui, chacune faite de tirets, avec deux-points facultatifs aux bords (`---`, `:---:`).
- **Une ligne du tableau** commence par `|`, blancs de tête permis ; la barre finale est facultative, comme chez career-ops. Ses cellules se coupent à chaque `|`, puis perdent leurs blancs de bord ; `—` et `-` valent une cellule vide.
- **Les autres colonnes** ne sont ni lues ni gardées : `#`, `Via`, `Score`, `PDF`, `Report`, `Notes`, et celles qu'on ajouterait.
- **La fin du tableau** est la première ligne qui ne commence pas par `|`. Toute ligne qui porte encore un `|` après elle refuse le fichier : une ligne qui a perdu sa barre de tête ne fait pas disparaître la suite en silence.
- **Rien n'est interprété** : ni gras, ni lien, ni HTML. Une cellule reste le texte qu'elle porte.
- **Le numéro d'une ligne** est celui de l'éditeur de texte : la première ligne du fichier est la ligne 1.

### Les bornes : une borne dépassée refuse tout le fichier

Le fichier fait 4 Mo au plus (4 194 304 octets), et le tableau 5 000 lignes au plus, sous la séparation. Ces bornes laissent plus d'une marge de deux à un suivi tenu depuis des mois, le seul qu'on ait mesuré, sans que son contenu soit lu. Le corps des deux routes est borné à 6 Mio (413) : le fichier en base64, son enveloppe et les lignes gardées. Une cellule trop longue ne refuse que sa ligne : sans guillemets, rien ne peut avaler les lignes suivantes.

### Le sens de l'import

De career-ops vers Sollicito seulement, autant de fois qu'on veut. Sollicito n'écrit jamais dans career-ops et ne lit aucun dossier : l'utilisateur choisit le fichier, la page en envoie les octets. Une ligne déjà importée n'est jamais mise à jour : après l'import, le suivi se tient dans Sollicito, et un réimport n'ajoute que les lignes nouvelles.

### Ce que devient une ligne

Une ligne se juge dans cet ordre, et prend un seul sort :

1. **Le nombre de cellules** : s'il n'est pas celui de l'en-tête, la ligne est invalide, sans rien lire de plus.
2. **Le statut** : `Evaluated`, `SKIP` ou `Discarded`, la ligne n'est **pas envoyée**. Elle est comptée à part, sans que ses autres cellules se jugent : rien d'elle n'entre.
3. **Les quatre cellules** : la date, l'entreprise, le poste et le statut se jugent ensemble, et chacun refusé donne son motif. Une ligne qui en a au moins un est **invalide**.
4. **Le doublon** (ci-dessous) : la ligne est déjà enregistrée, en double dans le fichier, doublon possible, ou à importer.

Les cellules suivent les règles de la saisie d'une candidature (#11), avec leurs messages :

- **`Company`** et **`Role`** sont des textes d'une ligne. `?` est refusé : un nom d'entreprise a au moins une lettre ou un chiffre.
- **`Date`** s'écrit `AAAA-MM-JJ`. Elle devient l'instant d'envoi à 00:00, heure du poste : une ligne du jour n'est jamais dans le futur, et 00:00 existe toujours en Belgique. Une date future, avant 2000, ou à une heure qui n'existe pas dans un autre fuseau, rend la ligne invalide, avec le message de la saisie. La date se corrige ensuite par la modification (#25).

### Les statuts : une table fermée, des passages rejoués

| career-ops | Sollicito | Passages rejoués, datés de l'import |
| --- | --- | --- |
| `Applied`, `Responded`, `Assessment` | Envoyée | aucun |
| `Interview` | Entretien | Envoyée → Entretien |
| `Offer` | Proposition | Envoyée → Entretien → Proposition |
| `Hired` | Acceptée | Envoyée → Entretien → Proposition → Acceptée |
| `Rejected` | Refusée | Envoyée → Refusée |
| `Evaluated`, `SKIP`, `Discarded` | pas envoyée, non importée | — |
| tout autre texte, alias et cellule vide compris | invalide : « statut sans équivalent », sans reprendre le texte | — |

- Les labels canoniques seuls, casse et blancs de bord libres.
- La candidature passe par les seuls passages permis du modèle de domaine, chacun daté par l'horloge de l'import, comme pour une candidature saisie après coup. Ils se corrigent ensuite comme les autres.
- `Responded` et `Assessment` n'ont pas d'équivalent : la candidature reste Envoyée, et la suite se note ensuite.

### Ce qui n'entre pas

Rien d'autre que l'entreprise, le poste, la date et le statut : ni `follow-ups.md`, ni les notes, ni le score, ni les rapports, ni `Via`, ni le lieu. Aucune relance n'est planifiée : le lendemain, le tableau de bord montre les candidatures importées sans aucune relance échue.

### Le doublon : sur des champs déjà en base

Une candidature importée se compare par trois valeurs que la base tient déjà, ou qui se calculent de ce qu'elle tient : la clé de son entreprise, son poste normalisé comme celui d'une offre (`PosteNormalise`), et le jour local de son envoi, dans le fuseau du poste.

- **Déjà enregistrée** : une candidature en base a les trois mêmes valeurs. La ligne est écartée sans accord : c'est le réimport.
- **En double dans le fichier** : une ligne d'avant du fichier, à importer ou doublon possible, a les trois mêmes valeurs. La ligne est écartée sans accord.
- **Doublon possible** : une candidature en base, ou une ligne d'avant du fichier à importer ou doublon possible, a la même clé et le même poste normalisé, à un autre jour. La ligne ne s'importe qu'avec l'accord, donné ligne par ligne dans l'aperçu, case décochée d'office, comme une ligne de CSV (ADR-0015). Une ligne d'avant compte qu'elle soit gardée ou non : le sort d'une ligne ne dépend pas de l'accord donné aux autres.
- La base se compare d'abord, puis le fichier.
- **Les doublons montrés** : pour chaque ligne, au plus les dix candidatures en base et les dix lignes d'avant les plus proches par le jour d'envoi, dans leur ordre, et le nombre de toutes. Sans cette borne, un fichier d'une seule entreprise et d'un seul poste ferait grossir le compte rendu au carré de ses lignes : 57 Mo à 5 000 lignes, et environ 1,2 Go contre une base déjà remplie du même poste (mesures du 2026-12-08, décision du pilote le même jour).

### Aperçu, transaction, copie : ceux de l'import CSV

- `POST /api/candidatures/import/apercu` n'écrit rien : il rend le sort de chaque ligne du tableau.
- `POST /api/candidatures/import` reçoit le même fichier et les numéros des lignes gardées (`garder`).
  - La base se copie d'abord, par la copie « Avant une restauration ou un import ». Sans elle, rien n'est importé (409).
  - Ensuite, l'examen se refait dans une seule écriture exclusive (`BEGIN IMMEDIATE`), et les entreprises neuves et les candidatures s'y enregistrent ensemble, ou rien ne l'est.
  - Si la base a changé depuis l'aperçu, l'import fait foi, et l'écran le dit.
- **L'entreprise** est reconnue par sa clé, ou créée une fois par fichier, sous le nom de la première ligne importée qui la désigne ; aucune n'est renommée.
- **Le transport** est celui de l'ADR-0015 : les octets en base64 dans un corps JSON strict, ni chemin ni nom de fichier, et l'API décode elle-même. Le corps de l'aperçu et de l'import, et le compte rendu, ne passent par aucun état gardé dans l'API.

### Les erreurs

- **Un fichier refusé** l'est en entier (400 sur `contenu`), par une sorte fixée par le code : vide, taille, encodage, aucun tableau reconnu, colonne lue répétée, séparation absente, tableau coupé, trop de lignes, aucune ligne. Le refus nomme une colonne dans la forme que l'en-tête emploie, par un nom que le code fixe, jamais par une cellule.
- **Une ligne invalide** est signalée par son numéro et ses motifs, sous `ligne` ou sous sa colonne (`date`, `company`, `role`, `status`, quelle que soit la forme de l'en-tête), jamais par son contenu.
- **Un accord mal formé** (un numéro qui n'est pas une ligne du tableau, ou répété) est refusé (400 sur `garder`), sans copie ni écriture. Un numéro qui désigne une autre ligne que celle d'un doublon possible est sans effet.
- La porte de la base retient l'import pendant une restauration, comme toute requête.

### Les journaux

Des comptes (lignes, à importer ou importées, écartées par sorte, pas envoyées, invalides) et la sorte d'un refus du fichier : jamais une cellule, une entreprise, un poste, une date ni le nom du fichier. Leurs numéros d'événement sont neufs.

### L'écran

Un bouton du tableau de bord ouvre l'écran : le choix du fichier, l'aperçu ligne à ligne, la case de chaque doublon possible, puis la confirmation et le compte rendu. Ses textes sont ceux que le mainteneur a validés mot pour mot. Une candidature en base, montrée depuis l'aperçu, s'ouvre dans sa fiche : l'aperçu est alors à refaire.

## Alternatives écartées

- **Lire aussi le TSV d'attente** : ce n'est qu'un fichier d'attente, que career-ops fusionne lui-même dans `applications.md`, et ses deux ordres de colonnes (statut puis score, ou l'inverse) se devineraient au contenu. #64 dit « tableau Markdown ou TSV » : le tableau suffit.
- **Les alias de career-ops**, pour les statuts et pour les autres langues de l'en-tête : une trentaine de noms en plusieurs langues, une liste figée de plus, qui suivrait mal la leur. En garder deux ou trois serait arbitraire. Seule la forme française de l'en-tête est admise, à côté de l'anglaise : c'est la langue de Sollicito, et celle d'un suivi qu'on aurait traduit.
- **Mettre à jour une candidature déjà importée** quand career-ops l'a fait avancer : un passage de plus, et une règle de rapprochement plus fragile ; une candidature changée dans Sollicito entrerait en conflit avec la ligne.
- **Une synchronisation dans les deux sens** : Sollicito écrirait dans les fichiers d'un autre outil.
- **Une colonne d'origine** (le `#` de career-ops) pour reconnaître le réimport : le format de l'export passerait en version 2 (ADR-0020), pour un numéro que career-ops peut réécrire.
- **La règle stricte seule**, sans doublon possible : la même candidature, datée autrement dans les deux outils, entrerait deux fois sans un mot.
- **`Discarded` en Retirée** : rien ne dit si la candidature était partie, et career-ops y range aussi les candidatures sans réponse. **`Assessment` en Entretien** : une épreuve en ligne n'est pas un entretien.
- **La date à midi** : future pour une ligne du jour avant midi. **La date du passage à `Applied`**, lue dans `status-log.tsv` : un second fichier, et un second format.
- **Planifier une relance** pour chaque candidature en cours : des centaines de relances échues d'un coup. **Une étape « Autre » portant la note** : le texte libre d'un autre outil, souvent écrit par une IA, entrerait dans l'historique.

## Conséquences

- **Positives** : un suivi tenu dans career-ops entre en une fois, après un aperçu qui n'écrit rien ; un réimport n'ajoute que le neuf ; un import fait par erreur se défait en restaurant la copie faite juste avant lui ; un arrêt brutal ne laisse jamais la moitié d'un fichier ; aucune migration, aucune colonne neuve, l'export inchangé.
- **Négatives** :
  - une ligne importée n'est jamais mise à jour : ce qui avance dans career-ops après l'import se reporte à la main ;
  - les envois sont datés à 00:00, souvent du jour de l'évaluation plutôt que de l'envoi, et se corrigent par la modification ;
  - les changements de statut sont datés du jour de l'import ;
  - `Discarded`, `Evaluated`, `SKIP` et les alias ne s'importent pas, et se saisissent à la main au besoin ;
  - un statut que career-ops ajouterait plus tard tombe en « statut sans équivalent » ;
  - chaque import ajoute une copie entière de la base, sans rotation, comme l'import CSV ;
  - un `|` mal placé décale une ligne, qui devient invalide par son nombre de cellules ; une ligne qui garde le bon nombre de cellules, mais mal rangées, passe, comme dans career-ops lui-même ;
  - le jour local d'un envoi se lit dans le fuseau du poste : réimporté après un changement de fuseau, une ligne peut devenir doublon possible au lieu de déjà enregistrée ;
  - la clé d'une entreprise est celle de la saisie, avec ses limites connues, dont le trait d'union conditionnel (U+00AD) que #80 (point 6) laisse ouvert : l'import peut grossir le nombre d'entreprises qu'un recalcul de clé toucherait, sans en changer la nature.

## À vérifier

- **Un vrai suivi** de career-ops s'importe sur l'exe de la version de test, aperçu puis import (contrôle à la main par le mainteneur, non bloquant).

## Sources

- [ADR-0001](0001-cadrage-architecture-v1.md), D10 ; [ADR-0004](0004-v1-resserree-paliers.md) ; [ADR-0005](0005-modele-de-domaine.md) ; [ADR-0015](0015-import-csv-des-offres.md) ; [ADR-0020](0020-export-des-donnees.md)
- Story : <https://github.com/moonn1000/sollicito/issues/64> ; normalisation des clés : <https://github.com/moonn1000/sollicito/issues/80>

Consultés le 2026-12-08, dans le dépôt public de career-ops, au commit `5dbfba0` du 2026-10-30 :

- `templates/states.yml` (les statuts, leurs alias, « exactly one of these values (case-insensitive) ») : <https://github.com/santifer/career-ops/blob/5dbfba07477067911aaada8834490e52b32d2315/templates/states.yml>
- `modes/tracker.md` (l'en-tête, la colonne `Via`, `Company = ?`, les fichiers d'attente) : <https://github.com/santifer/career-ops/blob/5dbfba07477067911aaada8834490e52b32d2315/modes/tracker.md>
- `tracker-utils.mjs`, `cell()` (`|` remplacé par ` / `, sans échappement) : <https://github.com/santifer/career-ops/blob/5dbfba07477067911aaada8834490e52b32d2315/tracker-utils.mjs>
- `tracker-parse.mjs` (les lignes qui commencent par `|`, `—` et `-` pour une cellule vide) et `tracker-aliases.json` (les alias des colonnes) : <https://github.com/santifer/career-ops/blob/5dbfba07477067911aaada8834490e52b32d2315/tracker-parse.mjs>
- `DATA_CONTRACT.md` (`data/applications.md`, source de vérité du suivi) : <https://github.com/santifer/career-ops/blob/5dbfba07477067911aaada8834490e52b32d2315/DATA_CONTRACT.md>
