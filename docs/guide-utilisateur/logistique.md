# Logistique

Le domaine **Logistique** couvre la préparation et la livraison des commandes. Il a quatre entrées à l'accueil.

| Entrée | À quoi elle sert | Remplace |
| --- | --- | --- |
| **Bons de livraison** | consulter, saisir, éditer et envoyer les BL ; retours de marchandises | ConsultationBL, EXP010 / EXP010S, EXP525 |
| **Livraisons à effectuer** | les lignes à livrer sur une période, avec stock, en-cours, OPR et pré-BL ; création du BL | LivraisonsAEffectuer |
| **Ordres de préparation** | les OPR : lignes à préparer par client, adresse, date et transporteur | OPR |
| **Pré-BL palettes** | palettes code-barre pointées sur les terminaux, transformation en BL | PreBL |

## Le circuit habituel

```mermaid
flowchart LR
    L["Livraisons à effectuer"] --> O["Ordre de préparation (OPR)"]
    L --> B["Bon de livraison"]
    O --> B
    P["Pré-BL palettes<br/>(pointage sur terminaux)"] --> B
    B --> F["Facturation"]
```

## Livraisons à effectuer

1. Choisir la période (semaine en cours par défaut) et les critères, puis **Chargement**.
2. Chaque ligne montre la quantité à livrer, le stock, l'en-cours de fabrication, le conditionnement, et si elle est déjà
   dans un OPR ou un pré-BL.
3. Cocher des lignes **d'un même dossier**, puis **Créer le BL** : la saisie du BL s'ouvre sur ces lignes.

## Bons de livraison

- **Liste** : une ligne par élément de BL (un dossier livré), les plus récents d'abord.
- **Fiche** : destinataire, transport, totaux, dossiers livrés avec leurs lignes, lots et emplacements, texte de pied.
  Depuis la fiche : **aperçu et impression** du BL en PDF, **envoi par e-mail**, **retour de marchandises**.
- **Nouveau BL** (produit fini, négoce), en trois temps : le dossier et les lignes à livrer, puis les quantités et les
  lots, puis le transport et la validation. Un dossier peut être ajouté à un BL existant.
- **BL divers** : un envoi sans stock ni commande (client, dossier ou fournisseur, désignations libres).
- **En-tête** : transport, destinataire, observations, texte de pied, modifiés une fois pour tout le BL.
- **Retour** : un nouveau BL à l'état R ; la marchandise rentre en stock au dépôt de retour.
- **Envoi groupé** : les BL d'un client sur une période, dans un message. Le certificat de conformité et la liste de
  colisage sont joints selon la fiche client.

## Ordres de préparation (OPR)

1. **Nouveau** : critères, puis les lignes livrables. On coche, on ajuste quantité, date, transporteur et options, et on
   valide. Les lignes sont regroupées en OPR par client, adresse, date et transporteur.
2. **Fiche** : modifier les lignes à préparer ou les retirer ; les lignes en préparation ou livrées sont en lecture.
3. **Livraison** : situation de la préparation ligne par ligne (palettes, cartons, colis), puis génération des BL et
   impression.

## Pré-BL palettes

1. **Nouveau** : client et adresse, en-tête, lignes de commande ajoutées par n° de commande, puis pour chaque article ses
   lots et ses palettes.
2. Les palettes sont **pointées sur les terminaux** ; la liste montre l'avancement du pointage.
3. **Récapitulatif palettes** : numérotation des palettes complètes et des palettes mixtes (**Calculer** pour voir,
   **Enregistrer** pour écrire).
4. Quand tout est pointé, le pré-BL peut être **transformé en BL**.

!!! note "À compléter"
    Les appels de livraison depuis le navigateur logistique et l'EDI, et l'impression directe pour les magasiniers,
    viendront plus tard.
