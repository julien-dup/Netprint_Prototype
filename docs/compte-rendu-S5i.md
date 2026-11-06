# Lot S5i — copie vers une autre destination (SPCHCO) et événements du dossier renouvelé (AB0019R2)

## Copie (SPCHCO / FCHCO puis écran 0 de DEV100)
- Destination CDESTI : **devis type** (RCOUT 'T' ; enlèvement 'E', port / adresse / transporteur à blanc, pas de lieu, fraction ni espacement, facturation '2' ; fabricant = initiales du profil AI00F), **client** ou **prospect** (conditions de livraison du type de produit VDCLAL…VDFATL, puis bloc « client changé » de l'écran 0).
- FCHCO efface aussi interlocuteur, honoraires, représentant, dossier précédent et **monnaie** ; l'écran 0 recharge représentant (CREPRE / DREPR), commission, quantité juste, monnaie (CMON du client, sinon SMON) et interlocuteur par défaut (PRT051).
- Prototype : fenêtre Saisie, carte « Copier » : destination *même tiers* (défaut), *autre client* (recherche), *prospect* (recherche), *devis type* → `…/saisie?mode=copie&dest=C&gen=&cli=` | `dest=P&prosp=` | `dest=T`.
- `Moteur/CopieDevis.cs` : `DestinationCopie` (normalisée : clés écrites), `CopieDevis.Appliquer` (clés et conditions de livraison) ; `CreationDevis.ErreurTiers` (contrôles du client / prospect de l'écran 0 : 3, 4, 74, 66, 70).
- `SaisieDevisService.OuvrirAsync(cle, mode, destination)` : contrôle du destinataire, conditions de livraison, `ChargementDevisDb2.LireTiers` (interlocuteurs, fiche, adresses), taux du pied de SPRECA pour le destinataire (comme une création, `TiersCreation`), commission recalculée ; `SessionSaisieDevis.Destination`, `AutreTiersCopie`, `TypeCoutCible` (contrôles de l'en-tête et de la livraison selon le type du nouveau devis).
- `EnteteDevis.DefautsCopie(…, autreTiers, devisType)` : interlocuteur source effacé pour un autre tiers ; fabricant du profil pour un devis type.
- `CreationDevisDb2.CreerAsync(…, destination)` : n° dans la table du nouveau type ('ND' / 'DT'), RCOUT remplacé dans toutes les tables, RGEN / RCLI / RPROSP / DEMON dans D5000F ; AX00F.DNBDEV + 1 pour un prospect destinataire. Les taux du pied (DET…) sont écrits pour toute copie.

**Changement pour la copie vers le même tiers** (fidélité à DEV100, écarts de S4b levés) : conditions de livraison reprises du type de produit et de la fiche, monnaie et taux du pied de la fiche actuelle. L'interlocuteur du devis source reste gardé (décision S5a).

## Renouvellement : événements du dossier (AB0019R2)
- DEV100 appelle AB0019R2 (type 'RENOUV') : événements AB0019 du dossier renouvelé (RDOSS + FADCLE) dont le type est marqué « à afficher au renouvellement » (DOS030, TEAPRE = 'O'), par type puis ligne : type, date, texte 1, texte 2.
- Prototype : bandeau repliable « Événements du dossier … » en tête de la saisie (`ChargementDevisDb2.LireEvenementsDossier`, `SessionSaisieDevis.EvenementsDossier`) ; liste vide si les tables sont absentes.

## Tests
`tests/NetPrint.Modules.Ventes.Tests/MoteurDevis/CopieDevisS5iTests.cs`. À essayer : copie vers un autre client (représentant, contact, adresses, monnaie), vers un prospect (DNBDEV), vers un devis type (n° 'DT', pas de livraison) ; renouvellement d'un devis dont le dossier a des événements.
