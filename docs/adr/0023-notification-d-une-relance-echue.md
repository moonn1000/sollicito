# ADR-0023 : la notification d'une relance échue : par l'hôte, un nombre sans nom, une fois par jour, un quatrième réglage

- **Statut** : acceptée ; critères et décisions acceptés par le pilote le 2026-12-15, après une relecture adversariale ; le choix « aucune notification au lancement » et les textes de l'écran validés mot pour mot par le mainteneur le même jour
- **Date** : 2026-12-15
- **Précise** : [ADR-0001](0001-cadrage-architecture-v1.md), D8 (une échéance, un rappel et un brouillon : le rappel, hors de la page) ; [ADR-0003](0003-hote-interface-webview2.md), « Durcissement de la fenêtre » (un geste neuf de l'hôte, que la page ne déclenche pas) ; [ADR-0004](0004-v1-resserree-paliers.md), « Ce qui attend la V2 » (la notification Windows d'une relance échue, faite) ; [ADR-0008](0008-sauvegardes-de-la-base.md) (un quatrième réglage dans `reglages.json`, et une seconde tâche de fond) ; [ADR-0011](0011-relances-et-brouillon.md) (le rappel d'une relance échue, à côté du tableau de bord)

## Contexte

La story #31 veut qu'on soit prévenu quand une relance arrive à échéance. Ses critères : au lancement, Sollicito signale les relances échues et celles du jour ; une notification de Windows, que l'on peut couper, prévient tant que Sollicito est ouvert. L'ADR-0004 la gardait pour la V2.

- **Le tableau de bord** montre déjà, depuis #14, les relances échues (échéance aujourd'hui ou avant, en date locale) et celles de la semaine, chacune avec son nombre, et le dit quand il n'y en a aucune. Le premier critère est donc tenu ; mais la liste, lue à l'affichage, ne changeait plus si Sollicito restait ouvert après minuit.
- **L'exe** est autonome, non signé, sans installeur (ADR-0004, D13), et la fenêtre WebView2 ne joint que l'application (ADR-0006, #155, #156, #158). Elle refuse toute permission que la page demanderait, celle des notifications comprise.
- **Les réglages** vivent hors de la base, dans `reglages.json`, chacun lu à part (ADR-0008) : le dossier des sauvegardes, le délai des relances (ADR-0011) et le fournisseur d'IA (ADR-0016).
- **Une tâche de fond** existait déjà dans le processus de l'API : les copies du jour (ADR-0008), qui attendent le lancement réussi, vérifient par une minuterie, et n'arrêtent jamais l'hôte sur une erreur.

## Décision

### Rien au lancement

Aucune notification au lancement : la fenêtre est devant, et le tableau de bord montre déjà les relances échues. La notification ne part qu'au changement de jour, Sollicito ouvert. Limite de ce choix, acceptée par le mainteneur : qui ouvre Sollicito le matin et le ferme le soir n'en reçoit jamais, et voit les relances échues dans le tableau de bord à chaque lancement.

La page, elle, compare chaque minute le jour local à celui de la liste lue, et relit les relances du tableau de bord quand il change : aucun appel tant que le jour ne change pas, et l'hôte n'y prend aucune part.

### Une notification par jour au plus, au changement de jour

Le rappel est une tâche de fond de l'API, sur le modèle des copies du jour : il attend le lancement réussi, puis vérifie le jour chaque minute.

- **Un seul état**, le dernier jour traité, posé au jour du lancement. Une vérification qui ne voit pas un jour plus récent ne fait rien, sans lire la base.
- **Un jour plus récent** fait lire le réglage, puis, s'il est activé, les relances échues ce jour-là, celles du tableau de bord, par la porte de la base. S'il y en a au moins une, une seule notification part, avec leur nombre.
- **L'état n'avance qu'après une lecture réussie** : notification envoyée, aucune relance échue, ou réglage coupé. Porte de la base fermée, pendant une restauration, ou erreur : l'état reste, et la vérification suivante réessaie.
- **Le temps** est le jour local du poste, comme l'échéance et le tableau de bord. Le passage de minuit, Sollicito ouvert, se voit à la vérification suivante ; un retour de veille, à la première vérification après le réveil, et plusieurs jours de veille ne donnent qu'une notification. Une horloge reculée ne donne rien : jamais deux notifications le même jour. Un changement de fuseau en cours de séance n'est vu qu'au lancement suivant, comme partout dans Sollicito.
- **Limite** : une horloge avancée par erreur rend le rappel muet jusqu'à ce jour-là, ou jusqu'au lancement suivant.
- **Les erreurs** sont notées au journal par leur type, sans donnée, et la vérification suivante réessaie : une exception qui sortirait de la tâche de fond arrêterait l'hôte (ADR-0008).

### Par l'hôte, avec une icône de la zone de notification

La notification passe par `NotifyIcon` de WinForms, déjà dans l'exe : aucun paquet neuf. L'API la demande à la fenêtre, qui l'affiche sur son propre fil. Sans fenêtre (l'API lancée seule, ses tests), rien ne s'affiche.

- **Une icône** de Sollicito paraît dans la zone de notification de la barre des tâches à la première notification, et reste jusqu'à la fermeture, pour qu'un clic depuis le centre de notifications ramène la fenêtre. Elle prend l'icône de la fenêtre ; son infobulle dit « Sollicito ». Elle part à la fermeture, et aussi sur l'erreur inattendue qui ferme Sollicito, avant qu'il ne quitte : sans quoi Windows garderait une icône fantôme.
- **Un clic** sur la notification ou sur l'icône ramène la fenêtre au premier plan, restaurée si elle était réduite. Aucune navigation forcée : une saisie en cours ne se perd pas.
- **La page n'en choisit ni le moment ni le texte** : aucune demande de la page à l'hôte n'est ajoutée. Limite : un script injecté qui a le jeton peut, par l'API comme l'utilisateur, créer une relance échue (une notification au prochain changement de jour) ou couper les notifications sans bruit. Le modèle de menaces l'écrit.

### Un nombre, aucun nom

La notification a pour titre « Relances à faire » et pour corps « Une relance est échue. Retrouvez-la dans le tableau de bord de Sollicito. », ou « 3 relances sont échues. Retrouvez-les dans le tableau de bord de Sollicito. ». Ni poste, ni entreprise, ni contact. Sollicito ne maîtrise pas ce que Windows montre sur l'écran verrouillé ni ce que garde le centre de notifications : peuvent y paraître le nom de l'application, ce titre et ce nombre, qui laissent deviner une recherche d'emploi, rien de plus. Windows permet de masquer les notifications sur l'écran verrouillé.

### Un quatrième réglage, activé d'usine

`notificationsDesRelances`, vrai ou faux, dans `reglages.json`. Absent, la notification est activée : #31 la veut « que l'on peut couper ». Il se lit à part, comme le délai : une valeur qui n'est pas un booléen vaut « activée », et l'écran le dit ; il ne s'écrit pas sur un fichier illisible en entier, que seul le choix d'un dossier des sauvegardes réécrit (ADR-0008). Le rappel le relit à chaque changement de jour : le couper vaut sans relancer Sollicito. Il n'entre pas dans les exports, comme les autres réglages (ADR-0020).

L'écran : une case dans la section « Relances » des réglages, sous le délai, enregistrée dès qu'on la coche ou la décoche. Pendant l'envoi, la case attend ; après un échec, elle revient à la valeur enregistrée, et l'écran le dit. La route `PUT /api/reglages/relances/notification` l'écrit ; `GET /api/reglages/relances` le rend avec le délai.

## Alternatives écartées

- **Une notification aussi au lancement**, s'il y a une relance échue : proposée au mainteneur, qui a gardé le tableau de bord seul au lancement.
- **Une notification de Windows « moderne »**, par les API de notification de Windows : elle demande un paquet neuf et de faire connaître l'application à Windows, ce qu'un installeur fait d'ordinaire ; l'exe n'a ni l'un ni l'autre.
- **La notification du navigateur intégré**, demandée par la page : la fenêtre refuse toute permission, et ce serait la page qui en choisirait le moment et le texte.
- **Nommer la candidature** quand une seule relance est échue : visible sur l'écran verrouillé.
- **Une notification par relance**, ou à chaque vérification : bruyante, et plusieurs par jour pour une même relance.
- **Notifier un jour seulement différent**, et non plus récent, du dernier traité : une horloge reculée donnerait deux notifications le même jour.

## Conséquences

- Une seconde tâche de fond tourne dans le processus de l'API, une vérification par minute, qui ne lit la base qu'au changement de jour.
- Une icône de Sollicito peut paraître dans la zone de notification ; elle n'y est pas tant qu'aucune notification n'est partie.
- Un quatrième réglage dans `reglages.json`, hors de la base et des exports.
- La page relit les relances du tableau de bord au changement de jour.

## À vérifier

- Sur un poste, à la main : la notification paraît ; un clic sur elle, un clic sur l'icône et un clic depuis le centre de notifications ramènent la fenêtre au premier plan, et non pas seulement clignotante dans la barre des tâches ; l'icône part à la fermeture. Le 2026-12-15, la version de test a fait partir pour de vrai une notification d'une relance fictive vers 10:01, et s'est fermée sans erreur : le mainteneur a vu la notification sur son écran. Les trois clics et le retrait de l'icône n'ont pu être ni joués ni observés : la séance qui menait l'essai n'avait pas accès à l'écran. Les tests prouvent la règle du jour, le texte et l'appel à l'avis ; ce qu'en fait Windows reste à vérifier.

## Sources

- Documentation de .NET, [`NotifyIcon.ShowBalloonTip`](https://learn.microsoft.com/dotnet/api/system.windows.forms.notifyicon.showballoontip) : l'info-bulle s'affiche dans la barre des tâches ; la durée demandée est dépréciée, la durée d'affichage suit les réglages d'accessibilité du système (lu le 2026-12-15).
- Story [#31](https://github.com/moonn1000/sollicito/issues/31) et épopée [#18](https://github.com/moonn1000/sollicito/issues/18).
