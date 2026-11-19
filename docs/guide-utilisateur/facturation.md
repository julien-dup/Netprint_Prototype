# Facturation

Une seule entrée à l'accueil, **Facturation**, avec quatre onglets.

| Onglet | À quoi il sert | Remplace |
| --- | --- | --- |
| **Factures** | chercher et consulter les factures et avoirs ; saisir une facture à partir de BL | ConsultationFactures, FAC080S, FAC085 / FAC150 |
| **Facturation automatique** | simuler puis générer les factures des BL facturables | FAC400 → FAC402P |
| **Envoi** | envoyer les factures par e-mail | EnvoideFactures |
| **Comptabilisation** | préparer puis générer les écritures comptables | FAC210 |

## Factures

- **Liste** : critères combinables, une ligne par facture ou avoir, les plus récentes d'abord ; les avoirs en négatif.
- **Fiche** (double-clic) : en-tête, totaux, envoi, éléments (commandes) et leurs lignes, liens vers la commande et le BL.
- Selon l'état de la facture :
    - **pas encore éditée** : modifier, supprimer la facture ou un de ses éléments, ajouter des BL ;
    - **à éditer** : **édition définitive**, après confirmation ;
    - **éditée** : avoir total ou d'un BL ; si elle n'est pas encore comptabilisée, remise « à éditer » pour la modifier ;
    - toute facture non supprimée : **copie** (une nouvelle facture du jour, ouverte en modification pour la corriger).
- **Saisie** : à partir d'un BL, d'une commande ou d'un donneur d'ordre, ses BL facturables pas encore facturés sont
  listés ; les BL cochés donnent une facture.

## Facturation automatique

1. Saisir les critères de lancement.
2. **Simuler** : rien n'est écrit. On voit les factures prévues, les anomalies, et les BL écartés avec la raison.
3. **Générer**, après confirmation : les factures sont créées **sur les mêmes critères que la dernière simulation**.

## Envoi des factures

1. Choisir le client facturé et la période : les factures éditées et pas encore envoyées s'affichent.
2. Cocher les factures : un message, un PDF par facture.
3. Destinataires : ceux du paramétrage d'envoi du client, sinon ses contacts « facture », plus des adresses saisies.
4. Deux façons d'envoyer :
    - **Préparer (Outlook)** : un brouillon à ouvrir dans Outlook, puis **Marquer envoyées** ;
    - **envoi direct** par le serveur de messagerie de la société : les factures sont marquées envoyées après l'envoi.

## Comptabilisation

1. Choisir une période ou une plage de n°, et l'utilisateur.
2. **Préparer** : calcule les écritures **sans rien écrire**. Liste par mois (factures puis avoirs), anomalies qui
   empêchent la comptabilisation (compte manquant, code ligne inconnu…), écritures de chaque facture en dépliant sa
   ligne, récapitulatif des comptes.
3. Corriger les anomalies, puis **📒 Comptabiliser** (après confirmation) : les écritures sont écrites.

Pour des factures déjà comptabilisées, le bouton devient **♻️ Regénérer** : il sert à retrouver un passage raté.
