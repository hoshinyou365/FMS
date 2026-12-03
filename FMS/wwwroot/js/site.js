const searchInput = document.querySelector("#gig-search");
const cards = [...document.querySelectorAll(".gig-card")];
const resultCount = document.querySelector(".results-count");
const emptyState = document.querySelector(".empty-state");

function updateThemeControls() {
    const isDark = document.documentElement.dataset.theme === "dark";

    for (const button of document.querySelectorAll("[data-theme-toggle]")) {
        button.setAttribute("aria-pressed", String(isDark));
        button.setAttribute("aria-label", `Switch to ${isDark ? "light" : "dark"} mode`);
        const label = button.querySelector(".theme-toggle-label");
        if (label) {
            label.textContent = isDark ? "Light mode" : "Dark mode";
        }
    }
}

for (const button of document.querySelectorAll("[data-theme-toggle]")) {
    button.addEventListener("click", () => {
        const isDark = document.documentElement.dataset.theme !== "dark";
        document.documentElement.dataset.theme = isDark ? "dark" : "light";

        try {
            localStorage.setItem("fms-theme", isDark ? "dark" : "light");
        } catch { }

        updateThemeControls();
    });
}

window.addEventListener("storage", event => {
    if (event.key === "fms-theme") {
        document.documentElement.dataset.theme = event.newValue === "dark" ? "dark" : "light";
        updateThemeControls();
    }
});

updateThemeControls();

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
