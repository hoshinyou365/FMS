const searchInput = document.querySelector("#gig-search");
const cards = [...document.querySelectorAll(".gig-card")];
const resultCount = document.querySelector(".results-count");
const emptyState = document.querySelector(".empty-state");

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
