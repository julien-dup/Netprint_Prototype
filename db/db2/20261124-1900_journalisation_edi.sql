-- =====================================================================
-- Journalisation des tables du tableau de bord EDI : le lien EDI105 d'un appel de livraison est écrit dans la transaction
-- de l'appel (NEG100, déjà journalisée) ; EDI100 (statut de la ligne EDI) le sera par les traitements suivants.
-- Tables existantes : seule leur journalisation change (aucune donnée ni structure modifiée). Le WinDev TableauBordEDI et
-- les scripts PHP de réception n'en sont pas affectés (ils n'ouvrent pas ces tables sous contrôle de validation).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Appliqué sur NP11F de test le 24/11. Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/EDI100) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/EDI105) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
