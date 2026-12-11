# StocksArticles PETREL, lot PET1 : version et lectures (10/12/2026)

*Suite de l'[analyse PET0](analyse-petrel.md) (§ 5 et § 7).* La version `PET`, libellée **« Stocks articles PETREL »**, rejoint
la famille Stocks articles. Avec ce lot, 12 fonctions sur 13 marchent pour PETREL comme dans son WinDev. La fonction 7
(Conditionner) marche aussi, mais sans les cartons propres à PETREL (lot PET2) ni la clôture de l'OPR (lot PET3).

## 1. Ce qui est fait

| Point | Réalisation |
|---|---|
| Version | `VersionsStocksArticles.Petrel` : code `PET`, libellé « Stocks articles PETREL », même menu (13 fonctions, mêmes droits `AUTO_*`) ; déclarée par `AddFamilleStocksArticles` ; menu commun choisi d'après la version de la session (`VersionsStocksArticles.De`) |
| Particularités | `IParticularitesStocks` (`Services/ParticularitesStocks.cs`), opération remplaçable : valeurs de StocksArticles par défaut, remplacées pour `PET` par `Versions/Pet/ParticularitesPet.cs`. Aucun test du code de version dans le code commun |
| Unités par opération | 100 pour StocksArticles, **160 pour PETREL** (décision du 10/12) : scans, préparation, transferts, cartons, sortie, inventaire |
| Réédition de l'étiquette d'une unité | Programme de la version : `DOS159NAV`, **`DOS155NAV` pour PETREL** (`PETediteEtiquetteSSCC`) |
| Lecture de l'OPR | PETREL : lignes **par commande puis article** ; commentaires de l'OPR **sur leurs lignes** (`OETXT1` à `OETXT4`, lignes vides retirées) ; **pas affichés à la préparation**, affichés au conditionnement |

Ce qui ne change pas : la référence client propre au client (`SPF022.ARREF`) que renvoie `PETgetOpr` ne sert qu'à l'étiquette
carton : elle vient avec le lot PET2.

## 2. Paramètres de la société 31

À saisir dans SAASPARVAL avant les essais (script relançable) :

```sql
MERGE INTO NP11F.SAASPARVAL V
USING (VALUES
    ('VERSIONS',        'PET'),
    ('EMPLPREBL',       'PREPA'),
    ('DEPOTSDEPRECIES', '4,24'),
    ('ETIQEXPNOM',      'PETREL'),
    ('ETIQEXPVILLE',    '45305 PITHIVIERS CEDEX')
) AS N (PACLE, PAVAL)
ON V.RSOC = 31 AND V.PADOM = 'ATELIER' AND V.PACLE = N.PACLE AND V.PAUSER = ' '
WHEN MATCHED THEN UPDATE SET PAVAL = N.PAVAL, PADMOD = CURRENT TIMESTAMP, PAUMOD = 'JDC'
WHEN NOT MATCHED THEN INSERT (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD)
    VALUES (31, 'ATELIER', N.PACLE, ' ', N.PAVAL, CURRENT TIMESTAMP, 'JDC');
```

Les autres clés gardent leur défaut, qui est déjà la valeur de PETREL : dépôts 1 et 2, `EMPLMS` 888, `EMPLPREPA` PREPA,
`TYPESTOCKPF` P1, `MVTTRANSFERT` TD, `MVTPREPA` TP, `MVTSORTIESIMPLE` SS, `MVTDESTRUCTION` DU, étiquettes 100 × 100 mm dans
`/home/etiquettesCAB`.

**En attente** : `PARTIEFIXESSCC`. Le `custom.ini` de PETREL donne 123456789 ; Julien vérifie si c'est la vraie partie fixe de
leurs SSCC. Sans valeur, un code de 9 caractères (inventaire, fiche d'une unité) n'est pas complété.

## 3. Tests

- `ParticularitesStocksTests` : particularités résolues d'après la version de la session, telles que la famille les enregistre
  (StocksArticles, PETREL, sans version).
- `MenuStocksArticlesTests` : PETREL a le menu de StocksArticles ; menu choisi d'après le code de la session.
- `ReglesPrepaTests` : commentaires gardés sur leurs lignes.
- `ReglesAtelierVersions` (architecture) : la version `PET` est servie à la tablette, déclarée avec les mêmes colonnes de droits.

## 4. Essai sur la tablette

Compte `USERS_TAB` de la société 31, `https://<VM>/atelier?societe=31` : bandeau « Stocks articles PETREL », 13 boutons selon
les droits ; préparation d'un OPR (lignes par commande, pas de commentaires), conditionnement (commentaires sur leurs lignes),
réédition d'une étiquette depuis Informations unité (`DOS155NAV`).
