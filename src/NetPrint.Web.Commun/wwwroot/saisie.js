// Comportements de saisie communs à tous les écrans (charte NetPrint, repris du WinDev).
// Chargé une fois par App.razor ; les écouteurs sont posés sur le document, ils valent donc pour tous les
// champs, y compris ceux affichés plus tard (bulles de filtre, fenêtres).
(() => {
    // Téléchargement d'un fichier produit par le serveur (TelechargementJs) : le navigateur l'enregistre ou l'ouvre
    // (un brouillon .eml s'ouvre dans Outlook)
    window.netprintTelecharger = async (nom, type, flux) => {
        const blob = new Blob([await flux.arrayBuffer()], { type });
        const url = URL.createObjectURL(blob);
        const lien = document.createElement('a');
        lien.href = url;
        lien.download = nom;
        document.body.appendChild(lien);
        lien.click();
        lien.remove();
        setTimeout(() => URL.revokeObjectURL(url), 10000);
    };

    // Téléchargement d'une adresse servie par le serveur (document d'une offre) : le navigateur l'enregistre et
    // Windows l'ouvre dans son application, sans quitter la page en cours
    window.netprintTelechargerUrl = (url) => {
        const lien = document.createElement('a');
        lien.href = url;
        lien.download = '';
        document.body.appendChild(lien);
        lien.click();
        lien.remove();
    };

    // Double-clic dans une zone date : date du jour.
    // On prévient Blazor par les événements « input » et « change » (@bind et saisie au fil de l'eau).
    document.addEventListener('dblclick', (e) => {
        const champ = e.target;
        if (!(champ instanceof HTMLInputElement) || champ.type !== 'date' || champ.disabled || champ.readOnly) return;
        const j = new Date();
        champ.value = `${j.getFullYear()}-${String(j.getMonth() + 1).padStart(2, '0')}-${String(j.getDate()).padStart(2, '0')}`;
        champ.dispatchEvent(new Event('input', { bubbles: true }));
        champ.dispatchEvent(new Event('change', { bubbles: true }));
    });

    // Glisser-déposer de fichiers : seules les zones prévues (champ fichier, ex. zone de dépôt des documents)
    // acceptent un fichier. Ailleurs, rien ne se passe (sinon le navigateur ouvre le fichier à la place de l'appli).
    const zoneFichier = (el) => el instanceof Element && el.closest("input[type='file']") !== null;
    for (const evenement of ['dragover', 'drop']) {
        document.addEventListener(evenement, (e) => {
            if (zoneFichier(e.target)) return;
            e.preventDefault();
            if (e.dataTransfer) e.dataTransfer.dropEffect = 'none';
        });
    }

    // Fenêtres internes (texte libre, sous-totaux, documents, échec, tags, dialogues…) : déplaçables en tirant
    // leur barre de titre. La fenêtre reste dans l'écran ; elle reprend sa place centrée à sa prochaine ouverture.
    document.addEventListener('mousedown', (e) => {
        if (e.button !== 0 || !(e.target instanceof Element)) return;
        const titre = e.target.closest('.voile .fenetre > .titre-fenetre');
        if (!titre) return;
        const fenetre = titre.parentElement;
        e.preventDefault();
        const depart = { x: e.clientX, y: e.clientY };
        const decalage = { x: Number(fenetre.dataset.dx || 0), y: Number(fenetre.dataset.dy || 0) };
        const r = fenetre.getBoundingClientRect();
        let bouge = false;

        const bouger = (m) => {
            let dx = m.clientX - depart.x, dy = m.clientY - depart.y;
            if (!bouge && Math.abs(dx) + Math.abs(dy) < 3) return;
            bouge = true;
            // Limites : la barre de titre reste visible
            dx = Math.min(Math.max(dx, -r.left), window.innerWidth - r.right);
            dy = Math.min(Math.max(dy, -r.top), window.innerHeight - r.top - 40);
            fenetre.dataset.dx = decalage.x + dx;
            fenetre.dataset.dy = decalage.y + dy;
            fenetre.style.transform = `translate(${decalage.x + dx}px, ${decalage.y + dy}px)`;
        };
        const fin = () => {
            document.removeEventListener('mousemove', bouger);
            document.removeEventListener('mouseup', fin);
            document.body.classList.remove('deplacement');
            if (!bouge) return;
            // Le relâchement au-dessus du voile ne doit pas fermer la fenêtre
            const bloquer = (c) => { c.stopPropagation(); c.preventDefault(); };
            window.addEventListener('click', bloquer, true);
            setTimeout(() => window.removeEventListener('click', bloquer, true), 0);
        };
        document.body.classList.add('deplacement');
        document.addEventListener('mousemove', bouger);
        document.addEventListener('mouseup', fin);
    });

    // F4 dans une zone de saisie : ouvre la recherche (bouton « … » du même champ), comme dans le WinDev
    document.addEventListener('keydown', (e) => {
        if (e.key !== 'F4' || !(e.target instanceof HTMLInputElement)) return;
        const bouton = e.target.closest('.champ, .ligne-champs')?.querySelector('.bouton-liste:not(:disabled)');
        if (!bouton) return;
        e.preventDefault();
        bouton.click();
    });

    // Ctrl + Maj + E : forcer l'encours du client dépassé (décision de David du 19/11, comme la touche Origine de DOS901).
    // L'écran ne pose le bouton caché « .bouton-forcer-encours » que pour un utilisateur qui en a le droit ; le dernier
    // affiché (fenêtre ouverte par-dessus la page) est celui qui sert
    document.addEventListener('keydown', (e) => {
        if (!e.ctrlKey || !e.shiftKey || e.altKey || e.code !== 'KeyE') return;
        const boutons = document.querySelectorAll('.bouton-forcer-encours:not(:disabled)');
        if (boutons.length === 0) return;
        e.preventDefault();
        boutons[boutons.length - 1].click();
    });

    // Menu contextuel ouvert au point du clic : ramené dans la fenêtre quand il dépasse d'un côté.
    // Il remonte s'il dépasse en bas, redescend s'il dépasse en haut, se décale s'il dépasse à droite ou à
    // gauche ; jamais d'ascenseur. Appelé après l'affichage du menu, qui porte ses coordonnées de clic dans son style.
    window.netprintMenuDansFenetre = (menu) => {
        if (!menu) return;
        const marge = 8;
        const boite = menu.getBoundingClientRect();
        let gauche = parseFloat(menu.style.left);
        let haut = parseFloat(menu.style.top);
        if (!Number.isFinite(gauche)) gauche = boite.left;
        if (!Number.isFinite(haut)) haut = boite.top;
        // Dépassement en bas puis en haut : un menu plus haut que la fenêtre se cale en haut
        if (haut + boite.height > window.innerHeight - marge) haut = window.innerHeight - boite.height - marge;
        if (haut < marge) haut = marge;
        if (gauche + boite.width > window.innerWidth - marge) gauche = window.innerWidth - boite.width - marge;
        if (gauche < marge) gauche = marge;
        menu.style.left = gauche + 'px';
        menu.style.top = haut + 'px';
    };

    // Zones numériques : ni flèches (masquées par app.css), ni molette, ni touches haut / bas pour changer la valeur
    const estNombre = (el) => el instanceof HTMLInputElement && el.type === 'number';
    document.addEventListener('wheel', (e) => {
        if (estNombre(e.target) && document.activeElement === e.target) e.preventDefault();
    }, { passive: false });
    document.addEventListener('keydown', (e) => {
        if (estNombre(e.target) && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) e.preventDefault();
    });

    // Journal des incidents : les 15 dernières actions (clic sur un bouton, un lien, une entrée de menu, une case ;
    // double-clic sur une ligne ; touches Entrée, Échap, F1-F12), gardées ici et relues par le serveur seulement quand
    // un écran plante (LimiteErreurNetPrint). Jamais le contenu des zones saisies.
    const actions = [];
    const noter = (texte) => {
        actions.push({ t: Date.now(), x: texte });
        if (actions.length > 15) actions.shift();
    };
    const libelle = (el) => (el.getAttribute('aria-label') || el.innerText || el.getAttribute('title') || '')
        .replace(/\s+/g, ' ').trim().slice(0, 80);
    const nomZone = (el) => {
        const etiquette = el.closest('label');
        return (etiquette && libelle(etiquette)) || el.getAttribute('aria-label') || el.getAttribute('placeholder')
            || el.getAttribute('name') || el.id || el.tagName.toLowerCase();
    };
    document.addEventListener('click', (e) => {
        const el = e.target instanceof Element
            ? e.target.closest('button, a, summary, [role=menuitem], [role=option], li, input[type=checkbox], input[type=radio]')
            : null;
        if (!el) return;
        if (el instanceof HTMLInputElement) noter((el.checked ? 'coche' : 'décoche') + ' « ' + nomZone(el) + ' »');
        else noter('clique « ' + (libelle(el) || el.tagName.toLowerCase()) + ' »');
    }, true);
    document.addEventListener('dblclick', (e) => {
        if (e.target instanceof Element && e.target.closest('tr')) noter('double-clic sur une ligne de la liste');
    }, true);
    document.addEventListener('keydown', (e) => {
        if (e.key === 'Enter' || e.key === 'Escape' || /^F([1-9]|1[0-2])$/.test(e.key)) {
            const ou = e.target instanceof HTMLElement && e.target.matches('input, select, textarea') ? ' dans « ' + nomZone(e.target) + ' »' : '';
            noter('touche ' + (e.key === 'Enter' ? 'Entrée' : e.key === 'Escape' ? 'Échap' : e.key) + ou);
        }
    }, true);
    window.netprintActions = () => actions.slice();

    // Taille des zones : une zone qui porte data-colonne="TABLE.COLONNE" n'accepte pas plus que sa colonne DB2
    // (colonnes.js, généré par outils/tailles_colonnes.py depuis la cartographie) : nombre de caractères pour un texte ;
    // pour un nombre, chiffres avant et après la virgule (NUMERIC(9,2) : 7 et 2). À la frappe comme au collage :
    // une saisie trop longue est refusée (la zone garde sa valeur précédente). Les services contrôlent aussi.
    const tailleZone = (el) => el instanceof HTMLElement && el.dataset && el.dataset.colonne
        ? (window.netprintColonnes || {})[el.dataset.colonne] : undefined;
    const estNumerique = (el, t) => t.length === 2 || (el instanceof HTMLInputElement && el.type === 'number');
    const nombreAdmis = (texte, t) => {
        const v = String(texte).trim().replace(/^[-+]/, '').replace(',', '.');
        if (v === '') return true;
        const [entiers, decimales = ''] = v.split('.');
        const precision = t[0], echelle = t.length === 2 ? t[1] : 0;
        return entiers.replace(/^0+(?=\d)/, '').length <= precision - echelle && decimales.length <= echelle;
    };
    document.addEventListener('focusin', (e) => {
        const el = e.target, t = tailleZone(el);
        if (!t) return;
        if (estNumerique(el, t)) el.dataset.valeurAdmise = el.value;
        else if (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement) el.maxLength = t[0];
    }, true);
    // Sur window, en capture : avant les gestionnaires de Blazor (@bind:event="oninput" ne voit jamais la valeur refusée)
    window.addEventListener('input', (e) => {
        const el = e.target, t = tailleZone(el);
        if (!t || !estNumerique(el, t)) return;
        if (nombreAdmis(el.value, t)) {
            el.dataset.valeurAdmise = el.value;
            return;
        }
        el.value = el.dataset.valeurAdmise ?? '';
        e.stopImmediatePropagation();
    }, true);

    // Recette du 18/11 : à l'entrée dans une zone d'une ligne (clic ou Tab), sa valeur est sélectionnée : la première touche
    // la remplace, comme sur l'écran 5250 ; un second clic dans la zone place le curseur normalement. Pas pour les zones
    // multilignes (textes), les dates, cases, listes et boutons. Chrome défait la sélection au relâchement du clic qui a
    // donné le focus : ce relâchement-là est neutralisé.
    const typesSelectionnes = ['text', 'number', 'search', 'tel', 'email', 'url', ''];
    let zoneSelectionnee = null;
    document.addEventListener('focusin', (e) => {
        const el = e.target;
        if (!(el instanceof HTMLInputElement) || el.readOnly || el.disabled) return;
        if (!typesSelectionnes.includes((el.getAttribute('type') || '').toLowerCase())) return;
        if (el.dataset.selectionAuFocus === 'non') return;      // exception éventuelle d'un écran
        try { el.select(); } catch { return; }
        zoneSelectionnee = el;
        setTimeout(() => { if (zoneSelectionnee === el) zoneSelectionnee = null; }, 500);
    });
    document.addEventListener('mouseup', (e) => {
        if (zoneSelectionnee && e.target === zoneSelectionnee) e.preventDefault();
        zoneSelectionnee = null;
    });

    // Copie d'un texte dans le presse-papiers (rapport d'incident) ; repli pour les navigateurs qui refusent l'API
    window.netprintCopier = async (texte) => {
        try {
            await navigator.clipboard.writeText(texte);
            return true;
        } catch {
            const zone = document.createElement('textarea');
            zone.value = texte;
            zone.style.position = 'fixed';
            zone.style.opacity = '0';
            document.body.appendChild(zone);
            zone.select();
            const copie = document.execCommand('copy');
            zone.remove();
            return copie;
        }
    };
})();
