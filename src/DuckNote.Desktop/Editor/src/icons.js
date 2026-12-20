// Le icone dei tasti dentro la nota (riquadri, blocchi di codice, ricerca): una famiglia sola,
// disegnate a tratto come quelle della barra, nel colore del testo. Ogni tasto con un'icona ha
// anche il suo nome in title e aria-label: chi non vede l'icona lo sente.

export const icon = (body, size = 14) => `<svg viewBox="0 0 16 16" width="${size}" height="${size}" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${body}</svg>`;

export const icons = {
  marker: icon('<path d="M3 13h5"/><path d="M5.5 10.5 11 5l2 2-5.5 5.5H5.5z"/><path d="m10 6 2 2"/>'),
  eraser: icon('<path d="M6 13h7"/><path d="m2.8 9.7 6-6a1.4 1.4 0 0 1 2 0l2.5 2.5a1.4 1.4 0 0 1 0 2L9.5 12.4 6 13H5L2.8 10.8a.8.8 0 0 1 0-1.1z"/><path d="m6.5 6 4 4"/>'),
  undo: icon('<path d="M5.5 4 2.5 7l3 3"/><path d="M2.5 7h7a3.5 3.5 0 0 1 0 7H7"/>'),
  redo: icon('<path d="m10.5 4 3 3-3 3"/><path d="M13.5 7h-7a3.5 3.5 0 0 0 0 7H9"/>'),
  wipe: icon('<path d="M3 4.5h10"/><path d="M6.5 4.5V3h3v1.5"/><path d="M4.5 4.5 5 13.5h6l.5-9"/>'),
  drop: icon('<path d="m4.5 4.5 7 7"/><path d="m11.5 4.5-7 7"/>'),
  // una matita che scrive: si comincia a disegnare
  draw: icon('<path d="M2.5 13.5c1.5-1 2.5-.5 3.5.5s2 .8 3-.2"/><path d="m9.8 2.7 2.5 2.5-6 6H3.8V8.7z"/>'),
  // fatto: il disegno torna fermo
  done: icon('<path d="m3 8.5 3.2 3L13 4.5"/>'),
  // una matita su una riga: si cambiano i numeri del grafico
  edit: icon('<path d="M3 13.5h10"/><path d="m10.3 2.7 2.5 2.5L6.8 11.2H4.3V8.7z"/>'),
  copy: icon('<rect x="5.5" y="5.5" width="8" height="8" rx="1.5"/><path d="M10.5 3.5v-.3A1.2 1.2 0 0 0 9.3 2H3.7A1.2 1.2 0 0 0 2.5 3.2v5.6a1.2 1.2 0 0 0 1.2 1.2h.3"/>'),
  copied: icon('<path d="m3 8.5 3.2 3L13 4.5"/>'),
  trash: icon('<path d="M3 4.5h10"/><path d="M6.5 4.5V3h3v1.5"/><path d="M4.5 4.5 5 13.5h6l.5-9"/><path d="M7 7v4M9 7v4"/>'),
  // la freccia del blocco di codice: aperto punta in giu', chiuso a destra (ruota con una transizione)
  fold: icon('<path d="m4.5 6 3.5 3.5L11.5 6"/>', 12),
  prev: icon('<path d="m10 3.5-4.5 4.5 4.5 4.5"/>'),
  next: icon('<path d="m6 3.5 4.5 4.5L6 12.5"/>'),
  swap: icon('<path d="M3 5.5h9"/><path d="m9.5 3 2.5 2.5L9.5 8"/><path d="M13 10.5H4"/><path d="M6.5 8 4 10.5 6.5 13"/>'),
  close: icon('<path d="m4.5 4.5 7 7"/><path d="m11.5 4.5-7 7"/>'),
};
