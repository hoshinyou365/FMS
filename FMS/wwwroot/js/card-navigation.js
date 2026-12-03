/* Accessible full-card navigation. Interactive child controls keep their own actions. */
document.addEventListener('click', event => {
    const card = event.target.closest('[data-card-link]');
    if (!card) return;
    if (event.target.closest('a, button, input, select, textarea, form, label, summary')) return;
    const destination = card.getAttribute('data-card-link');
    if (destination) window.location.assign(destination);
});

document.addEventListener('keydown', event => {
    if (event.key !== 'Enter' && event.key !== ' ') return;
    const card = event.target.closest('[data-card-link]');
    if (!card || event.target !== card) return;
    event.preventDefault();
    const destination = card.getAttribute('data-card-link');
    if (destination) window.location.assign(destination);
});
