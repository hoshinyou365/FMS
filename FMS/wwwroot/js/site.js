const searchInput = document.querySelector("#gig-search");
const cards = [...document.querySelectorAll(".gig-card")];
const resultCount = document.querySelector(".results-count");
const emptyState = document.querySelector(".empty-state");

const themeKey = "fms-theme";
const systemTheme = window.matchMedia("(prefers-color-scheme: dark)");
const themeButtons = document.querySelectorAll("[data-theme-toggle]");
let themePreference;

try {
    themePreference = localStorage.getItem(themeKey);
} catch { }

function applyTheme() {
    const isDark = themePreference === "dark" || (themePreference !== "light" && systemTheme.matches);
    document.documentElement.dataset.theme = isDark ? "dark" : "light";

    for (const button of themeButtons) {
        button.setAttribute("aria-pressed", String(isDark));
    }
}

for (const button of themeButtons) {
    button.addEventListener("click", () => {
        themePreference = document.documentElement.dataset.theme === "dark" ? "light" : "dark";

        try {
            localStorage.setItem(themeKey, themePreference);
        } catch { }

        applyTheme();
    });
}

systemTheme.addEventListener("change", applyTheme);
window.addEventListener("storage", event => {
    if (event.storageArea === localStorage && (event.key === themeKey || event.key === null)) {
        themePreference = event.newValue;
        applyTheme();
    }
});

applyTheme();

function updateResults(query = searchInput.value.trim().toLowerCase()) {
    let visibleCount = 0;

    for (const card of cards) {
        const matchesQuery = !query || card.dataset.search.includes(query);
        card.hidden = !matchesQuery;
        visibleCount += Number(matchesQuery);
    }

    resultCount.textContent = `${visibleCount} ${visibleCount === 1 ? "service" : "services"}`;
    emptyState.hidden = visibleCount !== 0;
}

if (searchInput && resultCount && emptyState) {
    searchInput.addEventListener("input", () => updateResults());
}

// Accessible mobile navigation for the public About / FAQ header.
for (const toggle of document.querySelectorAll("[data-site-nav-toggle]")) {
    const nav = document.getElementById(toggle.getAttribute("aria-controls"));
    if (!nav) continue;
    toggle.addEventListener("click", () => {
        const open = toggle.getAttribute("aria-expanded") !== "true";
        toggle.setAttribute("aria-expanded", String(open));
        nav.classList.toggle("is-open", open);
        toggle.setAttribute("aria-label", open ? "Close navigation menu" : "Open navigation menu");
    });
    nav.addEventListener("click", event => {
        if (event.target.closest("a")) {
            toggle.setAttribute("aria-expanded", "false");
            nav.classList.remove("is-open");
        }
    });
}

// Password visibility controls are deliberately client-side only.
for (const toggle of document.querySelectorAll("[data-password-toggle]")) {
    toggle.addEventListener("click", () => {
        const input = document.getElementById(toggle.dataset.passwordToggle);
        if (!input) return;
        const showing = input.type === "password";
        input.type = showing ? "text" : "password";
        toggle.textContent = showing ? "Hide" : "Show";
        toggle.setAttribute("aria-label", showing ? "Hide password" : "Show password");
    });
}

// Prevent accidental double submits and provide immediate feedback.
for (const form of document.querySelectorAll("form[data-loading-submit]")) {
    form.addEventListener("submit", () => {
        if (form.closest("[data-job-wizard]")) return;
        const button = form.querySelector("[data-submit-label], button[type='submit']");
        if (!button || button.disabled) return;
        button.dataset.originalText = button.textContent.trim();
        button.disabled = true;
        button.setAttribute("aria-busy", "true");
        button.textContent = form.closest(".login-panel") ? "Signing in…" : "Submitting…";
    });
}

// FAQ search filters the existing accessible details/summary accordion.
const faqSearch = document.querySelector("[data-faq-search]");
if (faqSearch) {
    const faqItems = [...document.querySelectorAll("[data-faq-list] details")];
    const faqCount = document.getElementById("faq-search-count");
    faqSearch.addEventListener("input", () => {
        const query = faqSearch.value.trim().toLowerCase();
        let visible = 0;
        for (const item of faqItems) {
            const match = !query || item.textContent.toLowerCase().includes(query);
            item.hidden = !match;
            if (match) visible++;
        }
        if (faqCount) faqCount.textContent = `${visible} ${visible === 1 ? "answer" : "answers"}`;
    });
}


// Searchable time-zone pickers across job forms and freelancer profiles.
for (const picker of document.querySelectorAll('[data-timezone-picker]')) {
    const search = picker.querySelector('[data-timezone-search]');
    const select = picker.querySelector('[data-timezone-select]');
    if (!search || !select) continue;
    const options = [...select.options].map(option => ({ option, text: option.textContent.toLocaleLowerCase(), value: option.value }));
    if (select.value) search.value = select.selectedOptions[0]?.textContent.trim() ?? '';
    search.addEventListener('input', () => {
        const query = search.value.trim().toLocaleLowerCase();
        for (const item of options) {
            item.option.hidden = Boolean(query && item.value && !item.text.includes(query) && !item.value.toLocaleLowerCase().includes(query));
        }
        if (select.selectedOptions[0]?.hidden) select.value = '';
    });
    search.addEventListener('keydown', event => {
        if (event.key !== 'Enter') return;
        event.preventDefault();
        const visible = options.find(item => item.value && !item.option.hidden);
        if (visible) { select.value = visible.value; search.value = visible.option.textContent.trim(); }
    });
    select.addEventListener('change', () => {
        const selected = select.selectedOptions[0];
        search.value = selected?.value ? selected.textContent.trim() : '';
    });
}
