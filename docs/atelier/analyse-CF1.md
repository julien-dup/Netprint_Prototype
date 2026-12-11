# CFP, lot CF1 : version (11/12/2026)

*Suite de l'[analyse CF0](analyse-cfp.md).* La version `CFP`, libellée **« Produits finis CFP »**, rejoint la famille Produits
finis avec le menu de PPG. Réponses de Julien (11/12) : fenêtres binaires réenregistrées en texte ; CFP à faire maintenant ;
code de `rest_netprintGRA` = production.

## 1. Ce qui est fait

| Point | Réalisation |
|---|---|
| Version | `VersionsProduitsFinis.Cfp` : code `CFP`, menu de PPG (mêmes libellés, droits, fonctions jamais affichées) ; **fonctions 9, 10, 11 en « bientôt »** : l'expédition de CFP est un autre métier (CF0 § 1), lots CF2 et CF3 ; dépôt de réception dans le bandeau et contrôlé à la connexion, comme PPG et GraphiDecor (même `login`) |
| Particularités | `Versions/Cfp/ParticularitesCfp.cs` : celles de GraphiDecor (déclaration au dépôt de réception de la tablette, stockage refusé hors des dépôts de la tablette ; pré-BL et fiche d'expédition au réglage de GraphiDecor, sans usage tant que l'expédition est en « bientôt ») |

## 2. Paramètres de la société 20

D'après `customCFP.ini` (production). À saisir dans SAASPARVAL quand la société 20 sera en base (script relançable) :

```sql
MERGE INTO NP11F.SAASPARVAL V
USING (VALUES
    ('VERSIONS',        'CFP'),
    ('EMPLMS',          '00'),
    ('EMPLPREPA',       'CHARGE'),
    ('EMPLPREBL',       'PREPA'),
    ('PARTIEFIXESSCC',  '370085210'),
    ('MVTTRANSFERT',    'TR'),
    ('MVTTRANSFERTLOG', 'TR'),
    ('MVTPREPA',        'SP'),
    ('DEPOTRECEPNP',    '1'),
    ('DEPOTRECEPP',     '3')
) AS N (PACLE, PAVAL)
ON V.RSOC = 20 AND V.PADOM = 'ATELIER' AND V.PACLE = N.PACLE AND V.PAUSER = ' '
WHEN MATCHED THEN UPDATE SET PAVAL = N.PAVAL, PADMOD = CURRENT TIMESTAMP, PAUMOD = 'JDC'
WHEN NOT MATCHED THEN INSERT (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD)
    VALUES (20, 'ATELIER', N.PACLE, ' ', N.PAVAL, CURRENT TIMESTAMP, 'JDC');
```

**Dépôts de réception** : réglages de **chaque tablette** (écran « Paramètres » du WinDev, `FEN_Param` :
`DepotRecepStkNonPaye`, `DepotRecepStkPaye`), pas du `custom.ini`. Valeurs de CFP données par Julien (11/12) : **stock non
payé = dépôt 1, stock payé = dépôt 3**, saisies ci-dessus (`DEPOTRECEPNP`, `DEPOTRECEPP`).

**Profil d'impression** : ce n'est pas un paramètre de la tablette. Le WinDev envoie aux éditions (`editeEtiquetteSSCC`,
`editeFicheExpedition`) le paramètre `operateur`, c'est-à-dire **le login saisi à la connexion** (`FEN_Connexion`). Le
prototype fait de même : profil = login de l'opérateur. `PROFILIMPR` (par utilisateur) ne sert qu'à le remplacer pour un
opérateur, rien à saisir pour CFP.

## 3. Tests

- `ParticularitesProduitsFinisTests` : particularités de CFP (celles de GraphiDecor) ; menu de PPG avec 9, 10, 11 en
  « bientôt » ; menu choisi d'après la session.
- `ReglesAtelierVersions` (architecture) : version `CFP` servie à la tablette, déclarée avec les colonnes de PPG.
