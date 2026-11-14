-- =====================================================================
-- Journalisation des événements d'un dossier AB0019 (lot P7b, BAG DOS595 : événements RBAT / EEPR écrits dans la transaction
-- du BAG, comme TRTMSG). AB009, ABCONTB, DIR100, EVE100, EVE105, DOS040 et AB001 le sont déjà.
-- Table existante : seule sa journalisation change (aucune donnée ni structure modifiée). Le RPG et le WinDev n'en sont pas
-- affectés (ils n'ouvrent pas cette table sous contrôle de validation).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Appliqué sur NP11F de test le 14/11. Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AB0019) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
