# Atelier « Produits finis » — lot T4 : Kimmel

Fonctions 2 « Envoi » (droit `AUTO_ENVOILOG`) et 4 « Réception » (`AUTO_RECEPLOG`) : aller-retour des palettes avec
l'entrepôt externe Kimmel par un emplacement de transit. La fonction 3 « Réception déstockage » n'est **pas reprise** (§ 3).
Sources : écrans EnvoiKimmel1 et 2, ReceptionKimmel1 et 2, ReceptionDestockage1 à 3 de ProduitsFinisPPG ; PHP rest_netprint
(`C:\SAAS\Outils\rest_netprint_PHP_Doc`, ArticlesControllerGRAPPG) : `PPGcontroleSSCC` (types ENK, REK), `GRAEmplacementsTransit`,
`GRAGenereTransit`, `GRAGenereReceptionKimmel`.

## 1. Parcours de la tablette

| Fonction | Adresse | Parcours |
|---|---|---|
| 2 Envoi | `/atelier/produits-finis/envoi` | Emplacement de transit (liste `STO050.ESOPT2 = O`) et scan de l'unité ou de la palette « G » (contrôle ENK) → l'unité, ou la palette et ses unités → Valider → retour au scan, l'emplacement reste choisi |
| 4 Réception | `/atelier/produits-finis/reception` | Scan des unités / palettes « G » (liste, lignes retirables) → Suivant : contrôle REK de la liste → unités à réceptionner (palettes avec leurs unités) → Valider → retour au scan |

## 2. Règles

- **ENK** : unité fabriquée, pas déjà dans l'emplacement de transit, pas groupée, statut 1 / 2 / 3 (hors palette « G ») ;
  l'emplacement choisi doit être un emplacement de transit (contrôle ajouté côté serveur : le terminal le tenait de sa liste).
- **REK** (unités scannées **et** unités des palettes « G » scannées) : fabriquée ; dans un **emplacement de transit**
  (`STO050.ESOPT2 = O`) ; groupée seulement sur une palette scannée ; pas déjà dans un dépôt de réception (payé ou non payé) ;
  statut 1 / 2 / 3 (hors « G »).
- **Envoi** (une transaction) : unités et unités des palettes « G » ; par unité (hors « G »), **A900F `TE`** si l'emplacement
  change ; **PROD_ENTITE** : emplacement de transit, opérateur de mise en stock ; **statut inchangé**. STOREVNAV.
- **Réception** (une transaction) : dépôt de destination = **réception payé** (`ATELIER / DEPOTRECEPP`) si le dépôt Kimmel de
  l'unité est facturé (`B100F.DFACTUR = O`), sinon **non payé** (`DEPOTRECEPNP`) ; par unité (hors « G »), **A700F `TK`** S / E
  (code `ATELIER / MVTTRANSFERTLOG`, script `db/db2/20261207-1700_SAASPARDEF_atelier_kimmel.sql`, défaut TK) ;
  **PROD_ENTITE** : dépôt, statut 2, opérateur de mise en stock. **L'emplacement reste celui de transit** (comme le PHP : le
  rangement se fait ensuite par la fonction 5 Stockage). STOREVNAV des deux dépôts.
- Statuts relus à l'écriture : 1 à 4 (`controleStatutsSSCC`).

## 3. Fonction 3 « Réception déstockage » : non reprise

Dans le WinDev, l'écran 1 demande un n° de déstockage dont la lecture est en commentaire ; l'écran 2 scanne des unités sans
contrôle (contrôle en commentaire) ; l'écran 3 appelle **`GRARegroupementPalette`** (fusion de palettes) et remet à zéro
l'écran… de la fusion (`FEN_RegroupementPalettes1`). C'est une copie inachevée de la fusion de palettes. Le bouton reste « bientôt »
au menu ; **à confirmer** : usage réel sur les terminaux, et règle attendue (réception d'une demande de déstockage EXP520 ?).

## 4. Écarts au PHP

- Transactions, unités verrouillées et statuts relus à l'écriture ; requêtes paramétrées.
- Envoi : emplacement de destination contrôlé (transit) par le serveur.
- Réception : dépôts de réception exigés (paramètres de la société) ; le PHP écrivait avec des valeurs vides si le terminal
  n'était pas paramétré.

## 5. Fichiers

- Partage : `EmplacementsTransitAsync`, `EnvoyerKimmelAsync`, `RecevoirKimmelAsync`, `ReceptionKimmel`, types ENK / REK,
  `EmplacementAtelier.Transit` ; adresses et fonctions 2 / 4.
- Serveur : `Donnees/AtelierDb2.Kimmel.cs` ; `UnitesAsync` lit le transit et, pour REK, les unités des palettes ;
  `ControlesUnites` (ENK, REK, `ContexteControle`) ; `ReglesMouvements.DepotReception` ; API `/api/atelier/kimmel/…`.
- Client : `PageEnvoiKimmel`, `PageReceptionKimmel`, `FicheEnvoi`.
- Tests : `ReglesKimmelTests`.

## 6. À vérifier en recette

- Emplacements de transit (`STO050.ESOPT2 = O`) et dépôts Kimmel (`B100F.DFACTUR`) de la société.
- `DEPOTRECEPP` / `DEPOTRECEPNP` saisis ; une réception va bien au dépôt payé pour un dépôt Kimmel facturé.
- Fonction 3 : utilisée ou non sur les terminaux ?
