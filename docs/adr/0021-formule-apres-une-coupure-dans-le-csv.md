# ADR-0021 : l'export CSV neutralise aussi une formule qui suit une coupure au milieu d'une cellule ; le format passe à la version 2

- **Statut** : acceptée ; critères et décisions acceptés par le pilote le 2026-12-08 (la règle, CR et LF compris, une version 2 commune aux deux formes, une ADR neuve) ; le point-virgule parmi les coupures, au-delà de la lettre de #127, accepté par le pilote le 2026-12-08
- **Date** : 2026-12-08
- **Précise** : [ADR-0020](0020-export-des-donnees.md), « Le CSV, pour un tableur » (la neutralisation) et « Le JSON, qui fait foi » (la version)

## Contexte

L'export CSV de l'ADR-0020 sépare ses cellules par `;`, et donne une apostrophe à une cellule dont le premier caractère est l'un des onze débuts d'OWASP (`=`, `+`, `-`, `@`, leurs formes pleine chasse, la tabulation, le retour chariot, le saut de ligne). Un tableur réglé sur la virgule, ou qui coupe aussi à la tabulation, fait pourtant une nouvelle cellule de ce qui suit une virgule ou une tabulation, au milieu d'une cellule que Sollicito a écrite (#127). Les guillemets ne protègent pas : un tableur réglé sur la virgule ne lit un guillemet qu'au début de son propre champ. La valeur `x,=1+2,` d'une deuxième colonne s'écrivait `1;x,=1+2,` ; coupée à la virgule, la ligne donnait le champ `=1+2`, une formule. L'ADR-0020 l'écrivait dans ses « Conséquences », et le tri de #118 l'avait reportée en V2.

## Décision

- **Les coupures** : la virgule, le point-virgule, la tabulation, le retour chariot et le saut de ligne. Ce sont les caractères auxquels un tableur peut couper une ligne, quel que soit son réglage. Le point-virgule y entre aussi, au-delà de la lettre de #127, qui ne nomme que la virgule et la tabulation : c'est le séparateur du CSV lui-même, celui d'Excel en français, et un lecteur qui coupe à lui sans tenir compte des guillemets trouverait sinon une formule dans une cellule qui en porte un. La protection est plus stricte, et elle suit l'oracle accepté, qui coupe la ligne écrite à chacune de ces cinq coupures.
- **La règle** : dans chaque cellule, une apostrophe s'insère devant un début d'OWASP qui ouvre la valeur, comme dans la version 1, et devant un début qui suit une coupure de la valeur d'origine. Au milieu d'une valeur, une coupure qui est aussi un début (la tabulation, une fin de ligne) ne reçoit pas d'apostrophe elle-même : le tableur coupe à elle, et seul ce qui la suit ouvre une cellule. Une fin de ligne d'une note ne reçoit donc pas d'apostrophe, mais une ligne de la note qui commence par `=`, `+`, `-`, `@` ou l'une de leurs formes pleine chasse en reçoit une, comme chaque ligne d'une liste à puces `-` ou `+` (`- A` s'écrit `'- A`). Les guillemets de la RFC 4180 s'appliquent ensuite, comme avant.
- **Exemples** : `x,=1+2,` s'écrit `x,'=1+2,` ; `a\t=1` s'écrit `a\t'=1` ; `a;=1` s'écrit `"a;'=1"` ; `=1+2";=1+2`, l'exemple d'OWASP, s'écrit `"'=1+2"";'=1+2"` ; `ligne 1\r\nligne 2` s'écrit `"ligne 1\r\nligne 2"`, entre guillemets comme en version 1, sans apostrophe ; `Missions :\n- A\n- B` s'écrit `"Missions :\n'- A\n'- B"`.
- **Le contrôle** : un oracle, dans les tests de l'écrivain CSV, coupe la ligne écrite à chaque coupure et n'y trouve aucun morceau qui commence par l'un des onze débuts, pour chaque début après chaque coupure, seul, au début, au milieu et en fin de valeur.
- **La version** : des valeurs du CSV changent, donc le format passe à la version 2. La version est commune aux deux formes (`FormatDeLExport.Version`) : le JSON, qui ne change pas, passe aussi à 2, et `docs/export.md` dit ce qui distingue la 2 de la 1.
- **Précision (#157, version 3)** : les blancs qui suivent une coupure sont passés avant de chercher un début de formule, et l'apostrophe se place devant le premier signe qui n'est pas un blanc (`a, =1` s'écrit `a, '=1`, `a,\t =1` s'écrit `a,\t '=1`). Un guillemet entre la coupure et la formule reste hors de la règle (`a,"=1`). Des valeurs changent encore, donc le format passe à la version 3, commune aux deux formes ; le JSON ne change pas, hors son numéro de version.

## Alternatives écartées

- **La virgule et la tabulation seules**, la lettre de #127 : une fin de ligne au milieu d'une cellule entre guillemets ouvre aussi une ligne, donc une cellule, chez un lecteur qui ne lit pas les guillemets.
- **Une apostrophe devant chaque coupure qui est aussi un début**, au milieu d'une valeur : elle mettrait une apostrophe au début de chaque ligne d'une note, sans rien protéger de plus, puisque le tableur coupe à ce caractère.
- **Un autre séparateur, ou le format `.xlsx`** : un changement de format plus large, une fonction neuve plutôt qu'un correctif ; hors du correctif 1.0.1.
- **Garder la version 1**, la neutralisation n'étant pas un champ : des valeurs changent, et l'ADR-0020 fait passer toute modification du format à la version suivante.

## Conséquences

- **Positives** : un tableur réglé sur la virgule, ou qui coupe à la tabulation, ne trouve plus de formule au milieu d'une cellule ; la règle se vérifie par un oracle, pas seulement par des exemples.
- **Négatives** :
  - le CSV s'éloigne un peu plus des valeurs d'origine : une apostrophe peut apparaître au milieu d'une cellule, devant un `-` après une virgule par exemple (`a,-5` s'écrit `a,'-5`). Le cas le plus courant est une liste à puces dans une note ou le texte d'une offre : chaque ligne qui commence par `-`, `+`, `=` ou `@` reçoit une apostrophe (`Missions :\n- A\n- B` s'écrit `"Missions :\n'- A\n'- B"`). Le JSON fait toujours foi ;
  - restent hors de la règle : un guillemet entre la coupure et la formule (`a,"=1`), et un séparateur qui n'est pas une coupure, comme l'espace. Une espace entre la coupure et la formule est neutralisée depuis la version 3 (#157) ;
  - ce qu'Excel et LibreOffice font d'une apostrophe au milieu d'une cellule, lus avec la virgule, n'est pas relevé par un test : il se vérifie à la main.

## Sources

- #127, « Export CSV : une formule après une virgule ou une tabulation ».
- [ADR-0020](0020-export-des-donnees.md), et la page « CSV Injection » d'OWASP qu'elle cite.
