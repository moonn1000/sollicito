# Le format de l'import du suivi de career-ops

- **Mis à jour le** : 2026-12-08, avec #64
- **Décision** : [ADR-0022](adr/0022-import-du-suivi-career-ops.md)

L'écran « Importer votre suivi career-ops », ouvert depuis le tableau de bord, lit le suivi de candidatures tenu dans career-ops, le fichier `data/applications.md`. Sollicito montre d'abord ce qu'il ferait de chaque ligne, dans un aperçu qui n'écrit rien ; il importe ensuite, en une seule fois, les lignes que l'utilisateur confirme. L'import va dans un seul sens : Sollicito n'écrit jamais dans career-ops. Ce document est la référence du format ; l'écran en reprend l'essentiel.

## Un exemple

Données fictives :

```text
# Applications Tracker

| # | Date | Company | Role | Score | Status | PDF | Report | Notes |
|---|------|---------|------|-------|--------|-----|--------|-------|
| 1 | 2026-11-03 | Lumière Verte SA | Comptable | 4.1/5 | Applied | ✅ | [001](reports/001.md) | Note fictive |
| 2 | 2026-11-05 | Brasserie Lune Rousse | Brasseur | 4.5/5 | Interview | — | — | — |
| 3 | 2026-11-06 | Atelier Fictif | Soudeur | 2.0/5 | Discarded | — | — | — |
```

La ligne 5 devient une candidature Envoyée, la ligne 6 une candidature passée en Entretien ; la ligne 7 n'est pas importée. Le même tableau peut nommer ses colonnes en français : `| Date | Entreprise | Rôle | Statut |`.

## Le tableau lu

Sollicito lit le premier tableau dont l'en-tête nomme ces quatre colonnes, dans l'ordre qu'on veut. Le texte qui le précède, le titre ou un autre tableau, n'est pas lu.

| Colonne | En anglais | En français | Règle |
| --- | --- | --- | --- |
| Date | `Date` | `Date` | `AAAA-MM-JJ` ; elle devient la date d'envoi (voir « La date d'envoi ») |
| Entreprise | `Company` | `Entreprise` | un texte d'une ligne, de 200 caractères au plus, avec au moins une lettre ou un chiffre : `?` est refusé ; l'entreprise de même clé est reprise, sous son nom enregistré, sinon elle se crée |
| Poste | `Role` | `Rôle` | un texte d'une ligne, de 200 caractères au plus |
| Statut | `Status` | `Statut` | un statut de career-ops (voir « Les statuts ») |

- **Les noms** se lisent sans tenir compte de la casse ni des blancs du début et de la fin, après normalisation Unicode (NFC). Les deux formes peuvent se mêler d'une colonne à l'autre ; une colonne nommée sous ses deux formes compte comme répétée, et refuse le fichier. Aucun autre nom ne compte, pas même les alias espagnols que career-ops connaît.
- **Les autres colonnes** ne sont ni lues ni gardées : `#`, `Via`, `Score`, `PDF`, `Report`, `Notes`, et toute colonne ajoutée.
- **La ligne qui suit l'en-tête** le sépare des lignes : autant de cellules que lui, chacune faite de tirets, avec des deux-points facultatifs aux bords (`---`, `:---:`).
- **Une ligne du tableau** commence par `|`, des blancs avant elle permis ; la barre de fin est facultative. Ses cellules se coupent à chaque `|`, puis perdent leurs blancs du début et de la fin ; `—` et `-` valent une cellule vide. Un texte d'une ligne refuse les caractères de contrôle et les autres caractères invalides, comme à la saisie d'une candidature.
- **La fin du tableau** est la première ligne qui ne commence pas par `|`. Après elle, une ligne qui porte encore un `|` refuse le fichier : une ligne qui aurait perdu sa barre de tête ne fait pas disparaître la suite en silence.
- **Rien n'est interprété** : ni gras, ni lien, ni HTML. Une cellule reste le texte qu'elle porte, et s'affiche comme du texte.

## L'encodage

- **UTF-8**, avec ou sans BOM, comme l'écrit career-ops. Tout autre encodage est refusé, UTF-16 compris, comme tout fichier qui porte un octet nul.
- **Les fins de ligne** : CRLF, LF ou CR seul.

## La date d'envoi

La date de la ligne devient l'instant d'envoi, à 00:00, heure du poste : une ligne du jour n'est jamais dans le futur. Dans career-ops, c'est la date de la ligne, souvent celle de l'évaluation de l'offre plutôt que celle de l'envoi : elle se corrige ensuite en modifiant la candidature. Une date dans le futur, ou avant le 1er janvier 2000, rend la ligne invalide.

## Les statuts

| career-ops | Sollicito | Changements de statut ajoutés, datés du jour de l'import |
| --- | --- | --- |
| `Applied`, `Responded`, `Assessment` | Envoyée | aucun |
| `Interview` | Entretien | Envoyée → Entretien |
| `Offer` | Proposition | Envoyée → Entretien → Proposition |
| `Hired` | Acceptée | Envoyée → Entretien → Proposition → Acceptée |
| `Rejected` | Refusée | Envoyée → Refusée |
| `Evaluated`, `SKIP`, `Discarded` | pas importée : rien ne dit que la candidature est partie | — |

- **Les noms de career-ops** se lisent tels quels, sans tenir compte de la casse. Tout autre texte, alias compris, et une cellule vide rendent la ligne invalide : « Ce statut de career-ops n'a pas d'équivalent dans Sollicito. »
- **Chaque candidature** part d'Envoyée, puis passe par les seuls passages permis jusqu'à son statut, chacun daté du jour de l'import, comme pour une candidature saisie après coup. Ces changements se corrigent ensuite comme les autres.
- **Une ligne pas envoyée** est comptée à part, sans que ses autres cellules se lisent : rien d'elle n'entre.

## Les lignes

- **Le numéro d'une ligne** est celui de l'éditeur de texte : la première ligne du fichier est la ligne 1.
- **Une ligne se juge** dans cet ordre : son nombre de cellules, puis son statut (pas envoyée), puis sa date, son entreprise, son poste et son statut ensemble, puis le doublon.
- **Une ligne invalide** n'est pas importée : une ligne qui n'a pas autant de cellules que l'en-tête, ou une cellule refusée par sa règle. L'aperçu donne son numéro et ses motifs, jamais son contenu.

## Les bornes

Au-delà d'une borne, le fichier est refusé en entier, et rien n'est importé :

- 4 Mo au plus (4 194 304 octets) ;
- 5 000 lignes au plus sous la séparation.

Un fichier vide, sans tableau dont l'en-tête nomme les quatre colonnes, dont l'en-tête nomme deux fois une colonne, sans séparation sous l'en-tête, coupé, ou dont le tableau n'a aucune ligne, est refusé de même. Une cellule trop longue ne refuse que sa ligne.

## Les doublons

Une candidature importée se compare par trois valeurs : son entreprise, par sa clé ; son poste, normalisé comme celui d'une offre ; et le jour de son envoi, dans le fuseau du poste. La base se compare d'abord, puis les lignes d'avant du fichier. L'aperçu dit le sort de chaque ligne ; l'import le refait, et fait foi si la base a changé entre-temps.

- **Déjà enregistrée** : une candidature en base a la même entreprise, le même poste et le même jour. La ligne est écartée. Réimporter le suivi, complété, n'importe donc que ses lignes nouvelles.
- **En double dans le fichier** : une ligne d'avant, à importer ou doublon possible, a les trois mêmes valeurs. La ligne est écartée.
- **Doublon possible** : une candidature en base, ou une ligne d'avant, a la même entreprise et le même poste, à un autre jour. La ligne ne s'importe que si l'utilisateur la garde, dans l'aperçu ; le sort d'une ligne ne dépend pas de l'accord donné aux autres. L'aperçu montre, pour chacune, au plus les dix candidatures en base et les dix lignes d'avant les plus proches par la date, et le nombre de toutes.
- **Une ligne déjà importée n'est jamais mise à jour** : ce qui avance dans career-ops après l'import se reporte dans Sollicito à la main.

## Ce qui n'entre pas

Rien d'autre que l'entreprise, le poste, la date et le statut : ni les notes, ni le score, ni les rapports, ni `Via`, ni le lieu, ni les relances de `data/follow-ups.md`. Aucune relance n'est planifiée : le lendemain, le tableau de bord montre les candidatures importées, sans relance échue.

## Une copie de la base avant chaque import

Avant d'importer, Sollicito copie la base, comme avant une restauration ou un import CSV ; l'aperçu n'en fait aucune. La copie paraît dans la liste des sauvegardes, sous « Avant une restauration ou un import », et se restaure comme les autres : c'est le retour en arrière d'un import fait par erreur. Si elle ne peut pas se faire, rien n'est importé. Ces copies ne s'effacent pas d'elles-mêmes : chaque import en ajoute une, de la taille de la base.

## Ce qui ne sort pas de la machine

La fenêtre de Sollicito lit le fichier et en envoie les octets à l'API locale, sur l'ordinateur ; ni son nom ni son chemin ne partent. Sollicito ne lit aucun dossier de career-ops, ni aucun autre de ses fichiers.
