-- =====================================================================
-- Journalisation des tables de l'outillage d'un dossier de fabrication (lot P7a, DOSAFC), pour les écrire dans les transactions :
-- e-mails d'envoi du BAG ABCONTB, fiches de composition AFC010 (AFC020 l'est déjà).
-- Tables existantes : seule leur journalisation change (aucune donnée ni structure modifiée). Le RPG et le WinDev n'en sont pas
-- affectés (ils n'ouvrent pas ces tables sous contrôle de validation).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Appliqué sur NP11F de test le 14/11. Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/ABCONTB) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AFC010) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
