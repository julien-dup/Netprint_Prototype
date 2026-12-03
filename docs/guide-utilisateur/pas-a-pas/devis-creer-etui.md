<!-- Fiche pas à pas générée par les parcours Playwright (tests/NetPrint.Parcours/Guide) : ne pas la modifier à la main, rejouer les parcours avec NETPRINT_PARCOURS_GUIDE=1. -->

# Créer un devis d'étuis (société 8)

Un étui pliant à pattes alternées, imprimé en une couleur sur une feuille de carton : un seul élément, des rubriques d'impression et de découpe, puis le façonnage (pliage-collage).

Valeurs reprises d'un devis réel (devis 35383/0/1 de la société 8). À chaque étape, le **guide création** (bouton **?** de la saisie) indique ce qu'il reste à faire.

## 1. Nouveau devis

Écran **Devis** (domaine Ventes), bouton **＋ Nouveau devis**.

![Étape 1](../images/devis-creer-etui-1.png)

## 2. Client et produit

Origine **Devis vierge**, type **Devis client ou prospect**. Saisir le client (411100 / 20), la **catégorie** (01) et la **sous-catégorie** (12) : elles déterminent le type de produit, donc les zones proposées, les machines et les rubriques. Le bouton **…** de chaque zone ouvre sa liste. Puis **Continuer** : rien n'est encore créé, le n° est attribué à l'enregistrement.

![Étape 2](../images/devis-creer-etui-2.png)

## 3. Le guide création

La saisie s'ouvre sur l'en-tête. Le bouton **?** (en haut à droite) ouvre le **guide création** : l'étape en cours et ce qui manque (✕ à renseigner, ! à vérifier). Un clic sur une ligne ouvre l'onglet et montre la zone ; la case **Vu** confirme une valeur proposée. Il ne bloque rien : on peut saisir dans l'ordre que l'on veut.

![Étape 3](../images/devis-creer-etui-3.png)

## 4. L'en-tête

Onglet **En-tête** : la **désignation** du devis, le **format fini** (largeur × hauteur × 3e côté) et le **% de gâche au tirage**. La **quantité** se saisit dans le bandeau des prix, en haut : chaque modification relance le calcul. Selon le type de produit, d'autres zones sont demandées (nombre d'éléments, fabricant…) : le guide les signale. Le représentant, l'interlocuteur et la norme sont repris du client.

![Étape 4](../images/devis-creer-etui-4.png)

## 5. Le premier élément

Onglet **Éléments** : un élément = une partie du produit imprimée ou coupée à part (ici « ETUI »). Saisir sa **désignation**, la **machine** (103), les **couleurs** recto / verso, les **poses** (12 par feuille), le **code papier** (3557 : sorte, grammage, format et prix sont repris de la fiche papier), le **format de tirage** et la **gâche fixe**. Le cadre **Calcul** montre aussitôt les tours, le poids et la valeur du papier.

![Étape 5](../images/devis-creer-etui-5.png)

## 6. Les rubriques de « ETUI »

Onglet **Fabrication**, bouton **🧩 Rubriques…** : cocher les rubriques de l'élément (PAO, encre, impression, découpe…). ★ marque celles proposées par défaut pour ce type de produit. Ici : 10, 20, 26, 31, 38, 56, 77, 78, 90.

![Étape 6](../images/devis-creer-etui-6.png)

## 7. Les réponses aux questions

Les rubriques posent leurs questions (nombre de modèles, % d'encrage, poses, longueur de découpe…) ; * marque une réponse obligatoire, une réponse par défaut est proposée. **Valider** crée les lignes de fabrication de l'élément.

![Étape 7](../images/devis-creer-etui-7.png)

## 8. Les lignes de fabrication

Après validation, l'onglet **Fabrication** montre les lignes calculées de l'élément (opérations, matières), avec leur valeur. **Modifier les lignes** affiche les réponses et permet de forcer une ligne ; **＋ Ajouter une ligne…** ajoute une opération, une matière ou une sous-traitance à la main. Même chose pour chaque élément.

![Étape 8](../images/devis-creer-etui-8.png)

## 9. Le façonnage

Toujours dans **Fabrication**, l'élément **Façonnage** porte ce qui concerne le produit fini : **Emballage par** (300 exemplaires par carton) et ses rubriques (ici 35:20), choisies comme pour un élément.

![Étape 9](../images/devis-creer-etui-9.png)

## 10. La livraison

Onglet **Livraison** : enlèvement ou livraison, nombre de lieux, transporteur. Les valeurs du client sont proposées ; le guide signale ce qui manque.

![Étape 10](../images/devis-creer-etui-10.png)

## 11. Le récapitulatif et le prix

Onglet **Récap** : le pied du devis (prix de revient, PV mini, PV conseillé) et l'**unité de vente**. Le **PV remis** (prix proposé au client) peut être saisi maintenant ou plus tard, depuis la saisie du devis.

![Étape 11](../images/devis-creer-etui-11.png)

## 12. Enregistrer

Quand le guide ne signale plus rien, **💾 Valider le devis** crée le devis et lui attribue son n°.

![Étape 12](../images/devis-creer-etui-12.png)

## 13. Confirmer

Une confirmation rappelle le **PRA** et le **PV conseillé** (et les anomalies de calcul éventuelles) avant de créer le devis : **Valider**.

![Étape 13](../images/devis-creer-etui-13.png)

## 14. Le devis créé

Le devis est créé (ici **35545/0/1**) et sa fiche s'ouvre : détail par atelier ou par élément, tableau des prix, offre. **🖨 Récapitulatif** ouvre son récapitulatif PDF.

![Étape 14](../images/devis-creer-etui-14.png)

Le récapitulatif du devis 35545/0/1 : [devis-creer-etui-recapitulatif.pdf](../images/devis-creer-etui-recapitulatif.pdf).

<!-- pdf: ../images/devis-creer-etui-recapitulatif.pdf -->

## À savoir

- **Copier un devis existant** est souvent plus rapide : liste des devis, **✏️ Saisie…** puis **Copier** (ou **Renouveler**). Le devis copié garde ses éléments et ses rubriques ; on retouche la quantité, les formats, le papier.
- **Annuler les modifications** revient aux valeurs d'origine ; **← Devis** quitte sans rien créer.
- Les valeurs modifiées sont marquées ● ; la valeur d'origine est dans la bulle de la zone.
