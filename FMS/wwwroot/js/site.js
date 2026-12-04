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
