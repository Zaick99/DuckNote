// Il movimento dentro al foglio: chi ha chiesto meno movimento (le impostazioni del Mac) vede solo
// il risultato.
export const still = () => typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;

// le curve della finestra (Ui/Motion.cs): cubic out per aprire, in-out per chiudere
export const easeOut = 'cubic-bezier(0.215, 0.61, 0.355, 1)';
export const easeInOut = 'cubic-bezier(0.645, 0.045, 0.355, 1)';
