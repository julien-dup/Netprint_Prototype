-- =====================================================================
-- Index sur la date d'ouverture des dossiers et commandes (AB001), pour les listes filtrées par date (liste des commandes,
-- liste des dossiers de fabrication). Même forme que AB001L28 (date de livraison). Sans lui, aucun index de AB001 ne commence
-- par société puis date d'ouverture : la recherche lit toutes les lignes de la société.
-- Index SQL, nom de moins de 10 caractères, préfixe SAAS : aucun programme RPG ni WinDev ne le référence (pas de recompilation).
-- Aucune donnée ni structure modifiée. L'index est tenu à jour à chaque écriture dans AB001.
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F).
-- Appliqué sur NP11F de test le 15/11 (création en 1,3 s pour 503 281 lignes). Mesure sur un mois de la société la plus
-- chargée : 92 à 101 ms avant, 9 à 28 ms après, même nombre de lignes.
-- Retour arrière : DROP INDEX NP11F.SAASAB01D;
-- =====================================================================

CREATE INDEX NP11F.SAASAB01D ON NP11F.AB001 (RSOC, CCDATA, CCDATM, CCDATJ, RDOSS, CCDCLE);

LABEL ON INDEX NP11F.SAASAB01D IS 'SaaS : dossiers par date d''ouverture';

-- Vérification : l'index existe, et QUERY_USE_COUNT augmente quand les listes filtrent par date
-- SELECT INDEX_NAME, COLUMN_NAMES, LAST_QUERY_USE, QUERY_USE_COUNT FROM QSYS2.SYSINDEXSTAT
--  WHERE TABLE_SCHEMA = 'NP11F' AND TABLE_NAME = 'AB001' AND INDEX_NAME = 'SAASAB01D';
