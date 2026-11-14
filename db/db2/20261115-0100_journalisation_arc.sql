-- =====================================================================
-- Journalisation de l'ARC d'un dossier de fabrication (lot P8a, ARC100) : l'enregistrement réécrit ARC100F (en-tête) et
-- ARC105F (lignes) dans une même transaction. AB001 (confirmation des prix, F14) l'est déjà.
-- Tables existantes : seule leur journalisation change (aucune donnée ni structure modifiée). Le RPG (ARC100, ARC100P, ARC103P,
-- ARC106, NEG510…) et le WinDev n'en sont pas affectés (ils n'ouvrent pas ces tables sous contrôle de validation).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Appliqué sur NP11F de test le 15/11. Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/ARC100F) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/ARC105F) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
