// =====================================================================
// Export Excel des grilles (règle du 24/11/2026 : toute grille est exportable vers Excel).
// Clic droit sur une table.grille → menu « 📊 Exporter vers Excel » → la grille est lue telle qu'elle est affichée
// (colonnes visibles, ordre du tri, filtres appliqués, textes de l'écran) et envoyée à ZoneExportExcel (Web.Commun),
// qui fabrique le .xlsx et le fait télécharger.
//   - Table marquée data-menu-propre : l'écran a son propre menu au clic droit sur les lignes ; il y ajoute une ligne
//     <li data-export-excel>, et le menu commun ne s'ouvre alors que sur l'en-tête.
//   - Liste longue (LignesGrille) : la ligne cachée data-export-grille dit quelle liste doit tout afficher le temps
//     de la lecture (sinon seules les lignes visibles seraient exportées).
// =====================================================================
(() => {
    let reference = null;      // ZoneExportExcel
    let derniereTable = null;  // grille du dernier clic droit
    let menu = null;           // menu commun ouvert

    const visible = (element) => element.getClientRects().length > 0;

    function fermerMenu() {
        menu?.remove();
        menu = null;
    }

    function ouvrirMenu(x, y) {
        fermerMenu();
        menu = document.createElement('ul');
        menu.className = 'menu-contextuel';
        menu.style.left = `${x}px`;
        menu.style.top = `${y}px`;
        const ligne = document.createElement('li');
        ligne.textContent = '📊 Exporter vers Excel';
        ligne.setAttribute('data-export-excel', '');
        menu.appendChild(ligne);
        document.body.appendChild(menu);
        window.netprintMenuDansFenetre?.(menu);
    }

    // Texte affiché d'une cellule : valeur d'un champ de saisie, libellé choisi d'une liste, sinon le texte visible
    function texteCellule(cellule) {
        const champ = cellule.querySelector('input:not([type=hidden]), select, textarea');
        if (champ) {
            if (champ.tagName === 'SELECT') return (champ.selectedOptions[0]?.text ?? '').trim();
            if (champ.type === 'checkbox' || champ.type === 'radio') return champ.checked ? 'Oui' : '';
            return (champ.value ?? '').trim();
        }
        return (cellule.innerText ?? '').replace(/\s*\n\s*/g, ' ').trim();
    }

    // En-têtes : grille des lignes du thead (rowspan / colspan pris en compte) ; pour chaque colonne, la cellule la plus
    // basse ; une cellule fusionnée sur plusieurs colonnes ne donne son texte qu'à la première.
    function entetes(table) {
        const rangs = table.tHead ? [...table.tHead.rows].filter(visible) : [];
        const grille = rangs.map(() => []);
        rangs.forEach((tr, r) => {
            let c = 0;
            for (const th of tr.cells) {
                if (!visible(th)) continue;
                while (grille[r][c]) c++;
                const hauteur = Math.max(1, th.rowSpan || 1), largeur = Math.max(1, th.colSpan || 1);
                for (let dr = 0; dr < hauteur && r + dr < rangs.length; dr++)
                    for (let dc = 0; dc < largeur; dc++) grille[r + dr][c + dc] = th;
                c += largeur;
            }
        });
        const nombreColonnes = Math.max(0, ...grille.map(l => l.length));
        const colonnes = [];
        for (let c = 0; c < nombreColonnes; c++) {
            let th = null, rang = -1;
            for (let r = grille.length - 1; r >= 0 && !th; r--) if (grille[r][c]) { th = grille[r][c]; rang = r; }
            const suite = c > 0 && th && grille[rang][c - 1] === th;
            colonnes.push({ entete: th && !suite ? texteCellule(th) : '', nombre: !!th?.classList.contains('nombre') });
        }
        return colonnes;
    }

    function lire(table) {
        const colonnes = entetes(table);
        const lignes = [];
        let premiere = true;
        for (const corps of table.tBodies) {
            for (const tr of corps.rows) {
                // ligne marqueur, espaces de la virtualisation (sans cellule), lignes masquées
                if (tr.hidden || tr.cells.length === 0 || !visible(tr)) continue;
                const ligne = [];
                for (const td of tr.cells) {
                    if (!visible(td)) continue;
                    const debut = ligne.length;
                    ligne.push(texteCellule(td));
                    for (let i = 1; i < Math.max(1, td.colSpan || 1); i++) ligne.push('');
                    if (premiere && td.classList.contains('nombre'))
                        for (let c = debut; c < ligne.length; c++) if (colonnes[c]) colonnes[c].nombre = true;
                }
                premiere = false;
                lignes.push(ligne);
            }
        }
        // Grille sans en-tête (ou plus large que lui) : colonnes sans titre, retirées à l'export si vides
        const largeur = Math.max(0, ...lignes.map(l => l.length));
        while (colonnes.length < largeur) colonnes.push({ entete: '', nombre: false });
        const titre = document.title.replace(/\s*·\s*NetPrint\s*$/, '').trim();
        return { titre, colonnes, lignes };
    }

    async function exporter(table) {
        if (!reference) return;
        const marqueur = table.querySelector(':scope > tbody > tr[data-export-grille]');
        const idGrille = marqueur?.getAttribute('data-export-grille') ?? null;
        let envoye = false;
        try {
            await reference.invokeMethodAsync('Preparer', idGrille);
            const octets = new TextEncoder().encode(JSON.stringify(lire(table)));
            envoye = true;
            await reference.invokeMethodAsync('Exporter', DotNet.createJSStreamReference(octets), idGrille);
        } catch (erreur) {
            console.error('Export Excel', erreur);
            if (!envoye) {
                try { await reference.invokeMethodAsync('Terminer', idGrille); } catch { /* circuit fermé */ }
            }
        }
    }

    document.addEventListener('contextmenu', (e) => {
        fermerMenu();
        const table = e.target.closest?.('table.grille');
        if (!table) return;
        derniereTable = table;
        if (table.hasAttribute('data-menu-propre') && e.target.closest('tbody')) return;   // menu de l'écran
        e.preventDefault();
        ouvrirMenu(e.clientX, e.clientY);
    });

    document.addEventListener('click', (e) => {
        const declencheur = e.target.closest?.('[data-export-excel]');
        if (menu && !menu.contains(e.target)) fermerMenu();
        if (!declencheur) return;
        fermerMenu();
        if (derniereTable?.isConnected) exporter(derniereTable);
    });

    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') fermerMenu(); });
    window.addEventListener('resize', fermerMenu);
    document.addEventListener('scroll', fermerMenu, true);

    window.netprintExport = {
        activer: (ref) => { reference = ref; },
        exporter,
    };
})();
