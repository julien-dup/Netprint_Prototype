# Ventes

Le domaine **Ventes** regroupe tout ce qui précède la fabrication et la livraison : chiffrer, vendre, connaître ses
clients et ses articles. Il a sept entrées à l'accueil.

| Entrée | À quoi elle sert | Remplace |
| --- | --- | --- |
| **Devis** | chercher, consulter, saisir et chiffrer les devis ; offres de prix | ConsultationDevis, saisie des devis, Offre.exe, Envoioffres |
| **Commandes clients** | commandes de négoce et de produit fini : en-tête, lignes, livraisons, lancement en fabrication, ARC | DOS500S, DOS505, NEG510 / NEG520, NEG515, ImportCommande, EnvoiARC |
| **Disponibilité articles** | stock par lot et par dépôt, OF, commandes et appels de livraison d'un article | navigateur logistique |
| **Clients** | fiche des clients et des prospects : identité, encours, CA, historique, documents | ConsultationClients |
| **Articles** | fiche article : stock, tarifs, nomenclature, références client ; modification | GestionArticles |
| **Produits** | fiche produit : tarifs quantités, prix devis, indices ; modification | Produits (MOD010) |
| **Proformas** | factures proforma des clients et des prospects, passage en commande | Proforma (PRO200) |

## Devis

### Trouver un devis

1. Ouvrir **Devis**. L'écran s'ouvre sur les critères, liste vide.
2. Saisir au moins un critère : n° de devis, client (compte général et compte client, ou **…** pour le chercher),
   prospect, dates, désignation… **▾ Plus de critères** en affiche d'autres (formats, papier, sous-traitance…) ; une
   étoile (`*`) signale des critères cachés déjà remplis.
3. **🔍 Rechercher** (ou Entrée). Les devis s'affichent, les plus récents d'abord.

Pas à pas illustré : [Trouver un devis et imprimer son récapitulatif](pas-a-pas/devis-trouver-imprimer.md) ; tous les
boutons, critères et colonnes de l'écran : [Liste des devis](reference/devis-liste.md).

Un représentant « imposé » ne voit que ses devis, quoi qu'il saisisse.

### Ce qu'on fait depuis la liste

Sélectionner un devis (un clic), puis :

| Bouton | Effet |
| --- | --- |
| **🔎 Détail du devis** (ou double-clic) | le détail complet, par atelier ou par élément |
| **✏️ Saisie…** | modifier le devis, en créer une nouvelle version, le copier ou le renouveler |
| **＋ Nouveau devis** | créer un devis |
| **📎 Documents** | les documents joints au devis |
| **✖ Échec** | saisir le motif d'échec du devis |
| **🏷 Tags** | les étiquettes du devis |
| **💶 Tableau des prix** | les prix pour toutes les quantités |
| **Σ Sous-totaux**, coefficients… | les récapitulatifs du calcul |
| **🖨 Récapitulatif** | le récapitulatif PDF du devis, dans un nouvel onglet |

Le clic droit sur une ligne propose les mêmes actions. **⚙ Paramètres** donne accès aux valeurs par défaut de l'écran
et aux modèles d'offre.

### Le détail d'un devis

Deux présentations, au choix (bouton **Par élément / Par atelier**) :

- **par atelier** : un onglet par atelier (sections, opérations, sous-totaux), puis Papier, Matières, Sous-traitance,
  Transport, Frais annexes ;
- **par élément** : le devis vu élément par élément.

La présentation par défaut se règle dans les **valeurs par défaut** de l'écran.

### Copier un élément (saisie du devis)

**⧉ Copier l'élément** ajoute une copie complète de l'élément en fin de liste. Jusqu'à l'enregistrement du devis, la
copie reste **liée** à l'élément copié (🔗) : toute modification de l'élément copié (zones, papier, machine, outils,
texte, rubriques, réponses, lignes) est reprise par la copie. Ce qui est modifié sur la copie elle-même (sa désignation,
une zone) est gardé, sauf si la même chose change ensuite sur l'élément copié ; une modification de la copie ne change
jamais l'élément copié. Le lien se rompt à l'enregistrement.

### Guide création (saisie du devis)

Le bouton **?** de la barre de la saisie (à gauche de « Annuler les modifications ») ouvre le **guide création**, une petite fenêtre, en bas à droite, qui laisse l'écran
utilisable. Elle montre **l'étape en cours** du devis (« Étape 2 sur 7 »), dans l'ordre : client, produit et quantité ;
chaque élément ; lignes de fabrication ; façonnage ; livraison ; prix et unité de vente ; enregistrement.

Chaque étape liste ce qui manque et les points à vérifier :

| Étape | Points (O : à renseigner, N : facultatif) |
|---|---|
| Client, produit et quantité | date de la demande (N), n° d'étude (N) |
| Élément | poses (O), machine (N), couleurs recto et verso si l'élément est imprimé (O), format de tirage (O), gâche variable (O), éléments identiques (N), n° d'outil ou de forme (N) |
| Lignes de fabrication | rubriques et réponses aux questions de chaque élément (O) |
| Façonnage | emballage par (O), rubriques et réponses aux questions (O) |

- ✕ : à corriger ou à renseigner ; ! : à vérifier ; ✓ : fait ;
- un clic sur une ligne ouvre l'onglet et met en surbrillance la zone ;
- la case **Vu** confirme un point : une valeur calculée (poses, format de tirage, gâche) suffit, mais doit être confirmée ;
  un point facultatif se coche même sans valeur ;
- une étape est faite quand tout y est corrigé et coché ; la suivante s'affiche alors ; la dernière montre le bouton
  d'enregistrement.

Le guide s'ouvre par le bouton **?**, depuis n'importe quel onglet, quand on crée un devis (nouveau devis, copie,
nouvelle version, hypothèse, renouvellement) ; il n'est pas proposé en modification d'un devis. **Toutes les étapes**, en bas de la fenêtre, montre ce qui est
déjà complété (✓) et affiche l'étape choisie ; **← Étape en cours** y ramène. Le guide ne bloque rien :
l'enregistrement suit ses propres contrôles.

### Les lignes de fabrication (saisie du devis)

Onglet **Fabrication** de la saisie : les lignes de l'élément (opérations, matières, sous-traitance), en lecture par
défaut ; **Modifier les lignes** affiche les rubriques et leurs questions, et rend les boîtes et commentaires saisissables.

- **clic** sur une ligne : elle est sélectionnée (ruban bleu) ;
- **double-clic** sur une ligne : la fenêtre de modification de la ligne ;
- **clic droit** sur une ligne : **✏ Modifier la ligne…** (comme le double-clic), **✕ Supprimer la ligne**,
  **📊 Exporter vers Excel**.

Une suppression est confirmée, et ne devient effective qu'à l'enregistrement du devis. Les lignes d'impression se
modifient et se suppriment aussi, mais elles sont recréées si la machine ou les couleurs de l'élément changent.
Une ligne modifiée à la main est marquée « forcée », comme dans l'ancien NetPrint : à la réouverture du devis, les
tableaux de calcul ne remplacent plus ses valeurs, sauf si l'un de leurs critères change.

### Texte technique et outils (saisie du devis)

- onglet **En-tête**, cadre **Texte technique** : 6 lignes de 40 caractères, enregistrées avec le devis ;
- onglet **Éléments**, cadre **Outils** : l'outil de l'élément (ou la forme de découpe, selon le type de produit) et
  deux outils supplémentaires, avec une recherche (🔍). Le numéro est contrôlé comme dans l'ancien NetPrint : outil
  inconnu, ou non utilisable sur la machine de l'élément. Changer l'outil ne recalcule pas le devis.

Dans le récapitulatif, le total « Mille + » du PRA devisé est la somme des lignes affichées.

### Les offres de prix

Depuis un devis : aperçu de l'offre en PDF, ou offre générée en `.docx` à retoucher dans Word. **Envoi groupé** : les
offres d'un client sur une période, dans un seul message. Les modèles et textes types se règlent dans
**⚙ Paramètres → Modèles d'offre de prix**.

## Commandes clients

1. **Liste** : deux vues, une ligne par commande (lignes dépliables, avancement des livraisons) ou une ligne par ligne
   de commande. Les pastilles d'état (en cours, partiellement livrée, livrée, soldée) filtrent la liste chargée.
2. **Fiche** (double-clic) : en-tête complet, lignes, livraisons (BL), factures, journal des lignes, historique du
   dossier.
3. **Nouvelle commande** : d'abord le client, le type, l'enseigne et la date, puis l'en-tête complet, puis les lignes.
4. Depuis la fiche :
    - **lignes** : ajout, modification, appels de livraison, reprise d'un devis ;
    - **import Excel** : lignes reprises d'un fichier du client, selon le modèle d'import du client ;
    - **lancement en fabrication** : pour chaque article, ce qui sert déjà la commande (OF, stock affecté) et ce qui
      reste à couvrir ; lancer un OF ;
    - **ARC** : aperçu PDF et envoi par e-mail ; envoi groupé des ARC d'un client sur une période ;
    - changement de client, facturation automatique.

## Clients, articles, produits, proformas

Même principe partout : critères, **Chargement**, double-clic pour la fiche.

- **Clients** : fiche en onglets. L'identité, puis les onglets commerciaux, lus à leur première ouverture : encours et
  CA sur trois ans, dernières commandes, BL et factures (avec liens vers leurs fiches), actions commerciales, contacts,
  adresses, documents. Un prospect devenu client mène à sa fiche client.
- **Articles** : par défaut, articles actifs et gérés en stock. Fiche en onglets (fiche, textes, conditionnement,
  qualité, appro / stock, étiquettes, BAG). **Modifier** pour l'identité et la vente ; clôture et réactivation selon
  vos droits.
- **Produits** : fiche, tarifs quantités, prix devis ; modification, clôture et réactivation selon vos droits.
- **Proformas** : recherche, saisie, PDF et passage en commande.

## Disponibilité articles

Pour un article : son stock par lot et par dépôt, ses OF en cours, les commandes et les appels de livraison qui
l'attendent. C'est l'ancien navigateur logistique.

!!! note "À compléter"
    Les pas à pas détaillés (saisie d'un devis, création d'une commande de bout en bout) seront ajoutés au fil de la
    recette, avec des captures d'écran.
