// Le icone dei tipi di voce, per la griglia, il pannello e l'editor.
import { ui as uiIcons } from '../common/icons.js';

const KIND_ICONS = {
  event: uiIcons.clock, leave: uiIcons.sun, birthday: uiIcons.cake, todo: uiIcons.todo, deadline: uiIcons.flag, note: uiIcons.note,
};
export const kindIcon = (kind) => KIND_ICONS[kind] ?? uiIcons.clock;
