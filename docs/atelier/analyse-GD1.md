# GraphiDecor, lot GD1 : version et écarts (11/12/2026)

*Suite de l'[analyse GD0](analyse-graphidecor.md) (§ 6 et § 7).* La version `GRAPHIDECOR`, libellée **« Produits finis
GRAPHIDECOR »**, rejoint la famille Produits finis avec le menu de PPG. Retenu le 11/12 (recommandation de GD0, accord de Julien) : l’expédition suit les
règles de PPG (pas de lot GD2).

## 1. Ce qui est fait

| Point | Réalisation | Source GraphiDecor |
|---|---|---|
| Version | `VersionsProduitsFinis.GraphiDecor` : code `GRAPHIDECOR`, même menu (19 fonctions, 12, 16 et 19 masquées), mêmes droits ; menu commun choisi d'après la version de la session (`VersionsProduitsFinis.De`) ; dépôt de réception dans le bandeau et contrôlé à la connexion, comme PPG (`login` = `PPGlogin`) | `FEN_Menu`, `login` |
| Particularités | `IParticularitesProduitsFinis` (`Services/ParticularitesProduitsFinis.cs`), opération remplaçable : valeurs de PPG par défaut, remplacées pour `GRAPHIDECOR` par `Versions/GraphiDecor/ParticularitesGraphiDecor.cs` | |
| Déclaration de fabrication | Au **dépôt de réception de la tablette** (`DEPOTRECEPNP`, à défaut dépôt principal) | `FEN_DeclarationFab2`, `GRAGenereSortieFab` |
| Stockage (fonction 5) | Unité refusée si elle n'est dans aucun dépôt de la tablette (`DEPOTRECEPNP`, `DEPOTRECEPP`), palettes groupées « G » exceptées | `FEN_StockageKimmel2` |
| Pré-BL (fonctions 9, 10, 11) | Palettes des seuls dépôts de la tablette : dépôt de stock payé si le pré-BL l'est (`EXP509.HSTOCKP` = O), non payé s'il ne l'est pas (N), l'un ou l'autre sinon | `preBL` |
| Fiche d'expédition | Programme **`DOS157NAV`** | `editeFicheExpedition` |

Déjà comme GraphiDecor dans le prototype : palettes du transfert de dépôt global créées au statut 2. Gardé de PPG : picking,
dépointage et contrôle du chargement (règles plus récentes, avec les mouvements A900F). Pas repris *(proposition de GD0 § 6,
non faite)* : dépôts annulés exclus de la liste des dépôts et unités de quantité nulle exclues des consultations, qui
changeraient toutes les versions.

## 2. Paramètres de la société 29

D'après le `custom.ini` de production (`customGRAPF.ini`). À saisir dans SAASPARVAL avant les essais (script relançable) :

```sql
MERGE INTO NP11F.SAASPARVAL V
USING (VALUES
    ('VERSIONS',        'GRAPHIDECOR'),
    ('DEPOTKIMMEL',     '5'),
    ('DEPOTKIMMELP',    '25'),
    ('EMPLMS',          'PROD'),
    ('EMPLPREPA',       'EXPE'),
    ('EMPLPREBL',       'PREPA'),
    ('MVTTRANSFERT',    'TR'),
    ('MVTTRANSFERTLOG', 'TR'),
    ('MVTPREPA',        'SP')
) AS N (PACLE, PAVAL)
ON V.RSOC = 29 AND V.PADOM = 'ATELIER' AND V.PACLE = N.PACLE AND V.PAUSER = ' '
WHEN MATCHED THEN UPDATE SET PAVAL = N.PAVAL, PADMOD = CURRENT TIMESTAMP, PAUMOD = 'JDC'
WHEN NOT MATCHED THEN INSERT (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD)
    VALUES (29, 'ATELIER', N.PACLE, ' ', N.PAVAL, CURRENT TIMESTAMP, 'JDC');
```

Les autres clés gardent leur défaut, qui est déjà la valeur de GraphiDecor : dépôts principal 1, principal payé 3, surplus 2,
déprécié 4 ; emplacements TRANSIT et DESTOCK ; type de stock P1 ; partie fixe vide ; entrée simple ES.

**Encore à fournir** (paramètres de la tablette, absents du `custom.ini`) : `DEPOTRECEPNP` et `DEPOTRECEPP` (dépôts de
réception, stock non payé et payé) et `PROFILIMPR` (profil d'impression des étiquettes). Sans dépôt de réception, la connexion
de la tablette est refusée, comme pour PPG.

## 3. Tests

- `ParticularitesProduitsFinisTests` : particularités résolues d'après la version (PPG, GRAPHIDECOR) ; menu de PPG ; menu
  choisi d'après la session ; palette du pré-BL dans les dépôts de la tablette ; stockage hors des dépôts de la tablette.
- `ReglesAtelierVersions` (architecture) : version `GRAPHIDECOR` servie à la tablette, déclarée avec les colonnes de PPG.

## 4. Essai sur la tablette

Compte `USERS_TAB` de la société 29, `https://<VM>/atelier?societe=29` : bandeau « Produits finis GRAPHIDECOR » ; déclaration
(dépôt de réception), stockage d'une unité hors des dépôts de la tablette (refus), pré-BL d'un client en stock payé et non
payé, fiche d'expédition (`DOS157NAV`).
