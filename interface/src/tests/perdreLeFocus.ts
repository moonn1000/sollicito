/**
 * Lâche le focus, comme un navigateur quand le bouton qui le porte devient inactif : jsdom, lui, l'y laisse.
 */
export function perdreLeFocus(): void {
  const ailleurs = document.body.appendChild(document.createElement("input"));
  ailleurs.focus();
  ailleurs.remove();
}
