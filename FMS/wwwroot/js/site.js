const searchInput = document.querySelector("#gig-search");
const cards = [...document.querySelectorAll(".gig-card")];
const categoryButtons = [...document.querySelectorAll(".category-item")];
const resultCount = document.querySelector(".results-count");
const emptyState = document.querySelector(".empty-state");
let activeCategory = "all";

function updateResults(query = searchInput.value.trim().toLowerCase()) {
    let visibleCount = 0;

    for (const card of cards) {
        const matchesCategory = activeCategory === "all" || card.dataset.category === activeCategory;
        const matchesQuery = !query || card.dataset.search.includes(query);
        const isVisible = matchesCategory && matchesQuery;
        card.hidden = !isVisible;
        visibleCount += Number(isVisible);
    }

    resultCount.textContent = `${visibleCount} ${visibleCount === 1 ? "project" : "projects"}`;
    emptyState.hidden = visibleCount !== 0;
}

searchInput.addEventListener("input", () => updateResults());

document.querySelector(".search-form").addEventListener("submit", (event) => {
    event.preventDefault();
    document.querySelector("#explore").scrollIntoView({ behavior: "smooth" });
    updateResults();
});

for (const link of document.querySelectorAll(".popular-searches a")) {
    link.addEventListener("click", () => {
        searchInput.value = link.dataset.query;
        updateResults();
    });
}

for (const button of categoryButtons) {
    button.addEventListener("click", () => {
        activeCategory = button.dataset.filter;
        categoryButtons.forEach((item) => item.classList.toggle("is-active", item === button));
        updateResults();
        document.querySelector("#explore").scrollIntoView({ behavior: "smooth", block: "start" });
    });
}

for (const button of document.querySelectorAll(".save-button")) {
    button.addEventListener("click", () => {
        const isSaved = button.getAttribute("aria-pressed") === "true";
        button.setAttribute("aria-pressed", String(!isSaved));
        button.innerHTML = isSaved ? "&#9825;" : "&#9829;";
    });
}

