# ADR-0024 : une base qui ne s'ouvre plus : la restauration proposée au lancement, une seule copie, un seul nouveau démarrage

- **Statut** : acceptée ; critères et décisions acceptés par le pilote le 2026-12-22 ; les quatre choix (« Les choix ») et les textes de l'écran validés mot pour mot par le mainteneur le même jour
- **Date** : 2026-12-22
- **Précise** : [ADR-0012](0012-restauration-d-une-sauvegarde.md) (la base qui ne s'ouvre plus, renvoyée à une story à part ; le remplacement d'une base dont l'en-tête ne se lit plus ; la taille de page attendue d'une copie ; la copie brute, qui ne se refait pas si elle est déjà gardée) ; [ADR-0003](0003-hote-interface-webview2.md), « Durcissement de la fenêtre » (un dialogue de l'hôte avant la fenêtre, que la page ne demande pas) ; [ADR-0008](0008-sauvegardes-de-la-base.md) (les copies de cette installation, relues sans en faire)

## Contexte

La base se prépare avant que la fenêtre n'existe. Une base abîmée au point de ne plus s'ouvrir arrêtait donc le lancement sur « Sollicito n'a pas pu démarrer son API locale. », ou, si une mise à jour attendait, sur un message qui accusait la place du disque. La section « Sauvegardes » et son bouton « Restaurer » restaient hors d'atteinte, alors que les copies étaient là. L'ADR-0012 l'écrivait comme limite (#96).

Relevés du 2026-12-22, sur SQLite 3.53.3, chaque abîmage essayé sans et avec un journal WAL valide laissé par un arrêt :

- **Le remplacement de l'ADR-0012 échouait sur les cas qui empêchent l'ouverture.** L'API de sauvegarde ouvre d'abord une transaction sur la base à remplacer, et SQLite y refuse un en-tête écrasé ou mis à zéro (`SQLITE_NOTADB`) et, sans journal, un fichier tronqué (`SQLITE_CORRUPT`). L'essai de l'ADR-0012 ne portait que sur des pages qui ne sont pas l'en-tête.
- **`SQLITE_DBCONFIG_RESET_DATABASE`**, posé sur la connexion à la base, la fait prendre pour vide, sans que son en-tête ni son schéma soient lus. Le remplacement réussit alors sur tous ces abîmages, et reste une transaction. La documentation de SQLite donne ce réglage avec `VACUUM` ; son usage avec l'API de sauvegarde vient de la lecture des sources de SQLite et de ces essais, que des tests gardent.
- **Sans journal WAL, cette transaction passe par un journal `-journal`** quand l'en-tête ne dit plus que la base est en WAL : SQLite écrit dans le fichier de la base avant la validation, et garde les pages d'avant dans ce journal. Pris au milieu d'une grosse copie, les fichiers se relisent à l'état d'avant dès la première ouverture en écriture, celle du lancement suivant.
- **Une copie saine passait pour étrangère** quand l'en-tête abîmé annonçait une autre taille de page : la vérification comparait la copie à la base en cours.

## Décision

### Reconnaître une base abîmée

Quand la préparation de la base échoue, la base se relit par `PRAGMA quick_check`, en lecture seule. Elle est abîmée si `quick_check` ne rend pas « ok », ou si SQLite répond `SQLITE_CORRUPT`, `SQLITE_NOTADB`, ou l'erreur générale `SQLITE_ERROR`, qu'il rend quand l'en-tête annonce un format de schéma inconnu. Le lancement lève alors `BaseAbimee`, sans chemin ni erreur d'origine. Une base saine, occupée, tenue par un autre programme, refusée, ou un disque en erreur gardent leur échec et leur message : la question ne se pose jamais sur elles. Un second lancement dit toujours que Sollicito est déjà ouvert, avant toute lecture de la base.

Deux précautions gardent cette règle :

- **sans le verrou du dossier**, la base ne se relit pas : l'échec ne vient pas d'elle, et un autre Sollicito pourrait y écrire pendant la question ;
- **une page que le disque ne rend pas** ne lève pas toujours d'erreur : `quick_check` peut la citer dans son rapport, avec un code (« unable to get the page. error code=… », pour un index par exemple) ou sans (« failed to get page … », pour une page de débordement ou de la liste libre). Sollicito reconnaît ces deux phrases, et les traite comme une erreur de lecture.

Une base abîmée qui s'ouvre quand même (une page touchée ailleurs, ou un fichier tronqué dont le journal WAL garde l'essentiel) n'est pas concernée : la fenêtre s'ouvre, et la restauration de l'ADR-0012 suffit.

### Chercher la copie

L'API qui n'a pas démarré garde ses services et son verrou du dossier. Les copies se relisent sur le disque, sans rien écrire ni copier, de la plus récente à la plus ancienne. Chacune se recopie et se vérifie comme pour une restauration (ADR-0012) ; la première saine se propose. La vérification s'arrête au bout de deux minutes ; la recopie, elle, n'a pas de borne. Une copie abîmée, étrangère, plus récente que l'exe, disparue ou illisible se passe.

Devant une base abîmée, la taille de page attendue est celle d'une base neuve de l'exe, et non plus celle de la base en cours, au lancement comme depuis les réglages.

Les candidates sont les copies du jour de cette installation, dans le dossier choisi et dans celui par défaut, et les copies d'avant une restauration, un import ou une mise à jour du dossier par défaut, à leur date. Une copie d'avant rangée dans un dossier choisi ne se propose pas : son nom ne dit pas de quelle installation elle vient.

### Demander, puis restaurer

- **Le dialogue** est celui de l'ADR-0012, « Annuler » par défaut, sans fenêtre propriétaire. Il donne la date de la copie et ce qui sera perdu, et ne promet aucun retour.
- **Sur le oui**, la restauration de l'ADR-0012 se mène telle quelle : la copie se retrouve et se revérifie, les fichiers abîmés se gardent dans une copie brute, puis la base se remplace. La copie se vérifie donc deux fois, avant la question et après le oui : elle a pu changer entre les deux.
- **L'API qui a échoué est libérée**, puis une autre se construit et démarre, une seule fois, et la fenêtre s'ouvre. Un second échec se dit, sans jamais reposer la question.
- **Sur le non**, ou le dialogue fermé, Sollicito s'arrête sans message, avec le code de sortie 1. Le lancement suivant repose la question.
- **Sans copie utilisable**, un message le dit. Si une copie au moins n'a pas pu se lire (la place qui manque, un support en erreur), le message est celui d'une restauration qui n'a pas pu se faire : la dire absente serait faux.
- **Si une copie plus récente que la proposée n'a pas pu se lire**, la question le dit : relancer Sollicito la fait réessayer.
- **Si le dossier choisi ne se lit pas**, ou le réglage qui le nomme, la question et le message le disent : une copie plus récente s'y trouve peut-être.

L'API se libère avant tout message : elle tient le verrou du dossier, et le message demande de relancer Sollicito.

### Remplacer une base abîmée

`SQLITE_DBCONFIG_RESET_DATABASE` se pose seulement quand `quick_check` dit la base abîmée, juste avant le remplacement. La mise à jour de la base (ADR-0008) et la restauration d'une base saine ne le posent jamais.

La copie brute ne se refait pas si la plus récente garde déjà cette base, octet pour octet, journal compris : des échecs ou des arrêts répétés n'empilent pas la même copie. Dans le doute, elle se refait. Rien ne s'efface.

### Les choix

| Question | Choix |
| --- | --- |
| Quelles copies se proposent ? | Seulement celles de cette installation : sur un dossier partagé, la plus récente peut être celle d'un autre poste |
| Après le oui ? | Sollicito s'ouvre aussitôt, sur la base restaurée |
| Le dossier choisi est débranché ? | La meilleure copie du disque se propose, avec un avertissement |
| Aucune copie utilisable ? | Le dire et s'arrêter, sans rien toucher |

### Ce que les journaux en disent

La base abîmée, la sorte de la copie proposée, le motif de chaque copie passée, le nombre de copies essayées sans succès, et une copie brute faite ou déjà gardée. Ni chemin, ni nom de copie, ni donnée.

## Alternatives écartées

- **Renommer la copie à la place de la base** : l'ADR-0012 l'écarte (antivirus, arrêt entre deux renommages, journal rejoué sur un autre fichier), et le remplacement en une transaction suffit.
- **Vider la base, puis y restaurer la copie** : deux transactions, et un arrêt entre les deux laisserait une base vide, qui s'ouvrirait sans rien dire.
- **Effacer le journal WAL avant de remplacer** : il réglerait la limite de la taille de page (« Conséquences »), mais contredirait l'ADR-0012, pour deux pannes à la fois.
- **Une liste de copies au lancement** : une fois Sollicito ouvert, les autres copies se restaurent depuis les réglages.
- **Repartir d'une base vide** : une autre décision, qui mérite sa propre story.
- **Un écran d'attente pendant la recherche** : elle dure en général un instant.

## Conséquences

- **Positives** : une base abîmée ne bloque plus l'utilisateur quand une copie est là ; il voit la date de la copie avant de dire oui ; ses fichiers abîmés restent gardés ; un arrêt, à toute étape, laisse la base abîmée telle quelle ou la base restaurée.
- **Négatives** :
  - une base dont l'en-tête annonce une autre taille de page valide, et qui a encore un journal WAL valide, ne se remplace pas : SQLite refuse une copie d'une autre taille de page que celle d'une base en WAL. Il faut deux pannes à la fois ; la base ne change pas, et le message le dit ;
  - un fichier coupé au milieu d'une page, si un arrêt interrompt son remplacement, revient complété de zéros jusqu'à la fin de cette page. Aucune donnée ne se perd, et la copie brute, faite avant, garde les octets d'origine ; une seconde copie brute s'écrit alors au lancement suivant ;
  - avant la question, SQLite peut reporter dans la base les données validées d'un journal WAL en attente, même quand l'en-tête ne se lit pas : la copie brute les garde alors dans son fichier, et non dans son journal ;
  - un lancement qui s'arrête sur une base abîmée peut laisser à côté d'elle un journal WAL vide et son index `-shm`, que SQLite crée pour lire une base en WAL. Ils ne portent aucune donnée, et SQLite les reprend ou les retire à l'ouverture suivante ;
  - une vieille copie restaurée devient la base, et la copie du jour se refait à partir d'elle : elle remplace celle du même jour, qui pouvait être meilleure. Celles des autres jours restent, dans la limite de la rotation. C'était déjà vrai depuis l'ADR-0012 ;
  - la copie la plus récente peut être celle d'avant une restauration, donc l'état que l'utilisateur avait voulu quitter ; la date le montre, et les autres copies restent dans les réglages ;
  - si le poste a changé de nom, ses anciennes copies du jour passent pour celles d'une autre installation (ADR-0008), et ne se proposent pas ;
  - si le dossier par défaut existe mais que son contenu ne se liste pas, le message dit qu'aucune sauvegarde utilisable n'a été trouvée, sans dire que le dossier n'a pas pu se lire ;
  - si le fichier des réglages ne se lit pas, Sollicito ne sait plus si un dossier était choisi : la question et le message parlent alors d'un dossier choisi, même à qui n'en a jamais choisi ;
  - rien ne s'affiche pendant la recherche, qu'un partage réseau débranché ou une grosse copie peut allonger.

## À vérifier

- **Le vrai dialogue de Windows, sur l'exe publié**, à la main : sans fenêtre derrière lui, il passe au premier plan ; « Annuler » est le bouton par défaut ; l'annuler ou le fermer ne change rien ; « Restaurer » ouvre Sollicito. L'exe publié prend toujours le dossier de données du compte Windows : l'essai se fait donc sous un autre compte, ou dans une machine virtuelle, jamais sur le dossier d'un utilisateur.
- **Un disque plein**, comme pour l'ADR-0012 : les essais injectent l'erreur.

## Sources

- Story : <https://github.com/moonn1000/sollicito/issues/96>
- [ADR-0003](0003-hote-interface-webview2.md) ; [ADR-0008](0008-sauvegardes-de-la-base.md) ; [ADR-0012](0012-restauration-d-une-sauvegarde.md)
- Essais du 2026-12-22, sur le SQLite de `Microsoft.Data.Sqlite` 10.0.15 (3.53.3), gardés dans `RemplacementDeLaBaseTests.cs` et `VerificationDUneCopieTests.cs`
- SQLite, `SQLITE_DBCONFIG_RESET_DATABASE` : <https://www.sqlite.org/c3ref/c_dbconfig_defensive.html> ; `sqlite3_backup_step`, qui rend `SQLITE_READONLY` pour une base en WAL d'une autre taille de page : <https://www.sqlite.org/c3ref/backup_finish.html>
