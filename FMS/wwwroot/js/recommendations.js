(() => {
    'use strict';
    const root = document.querySelector('[data-recommendations]');
    if (!root) return;
    const jobId = root.dataset.jobId;
    const status = root.querySelector('[data-status]');
    const error = root.querySelector('[data-error]');
    const results = root.querySelector('[data-results]');
    const refresh = root.querySelector('[data-refresh]');
    const token = root.querySelector('[name="__RequestVerificationToken"]').value;
    let pending = false;
    let dirty = false;
    const refine = document.querySelector('[data-recommendation-refine]');
    refine?.addEventListener('input', () => { dirty = true; });
    refine?.addEventListener('change', () => { dirty = true; });

    function element(tag, text, className) {
        const node = document.createElement(tag);
        if (text != null) node.textContent = text;
        if (className) node.className = className;
        return node;
    }
    function showError(message) { error.textContent = message; error.hidden = false; }
    async function post(action, values = {}) {
        const body = new URLSearchParams({ __RequestVerificationToken: token, ...values });
        const response = await fetch(`/Recommendations/${action}/${jobId}`, { method: 'POST', body, headers: { Accept: 'application/json' }, credentials: 'same-origin' });
        if (response.redirected || response.status === 401 || response.status === 403) throw new Error('Your session has expired or access has changed. Sign in again to continue.');
        if (response.status === 429) throw new Error('You have refreshed several times. Please wait a minute before trying again.');
        if (response.status === 404) throw new Error('This project is no longer available for recommendations. Return to your project to check its status.');
        const type = response.headers.get('content-type') || '';
        const data = type.includes('application/json') ? await response.json() : null;
        if (!response.ok) throw new Error(data?.message || 'Recommendations are temporarily unavailable. Please try again.');
        if (!data) throw new Error('The response could not be read. Reload this page and try again.');
        return data;
    }
    function card(item, index) {
        const article = element('article', null, 'recommendation-card');
        const heading = element('div', null, 'recommendation-card-heading');
        const identity = element('div');
        identity.append(element('span', `MATCH ${index + 1}`, 'eyebrow'), element('h3', item.name));
        const score = element('div', null, 'recommendation-score');
        score.setAttribute('aria-label', `Relevance score ${item.matchScore} out of 100`);
        score.append(element('strong', item.matchScore), element('span', '/ 100 relevance'));
        heading.append(identity, score);
        article.append(heading, element('p', item.summary, 'recommendation-summary'));
        if (item.matchedSkills.length) {
            const skills = element('ul', null, 'recommendation-skills');
            item.matchedSkills.forEach(skill => skills.append(element('li', skill)));
            article.append(skills);
        }
        article.append(element('p', item.explanation, 'recommendation-explanation'));
        const facts = element('dl', null, 'recommendation-facts');
        const fact = (name, value) => { const group = element('div'); group.append(element('dt', name), element('dd', value)); facts.append(group); };
        fact('Budget fit', item.budgetCompatibility);
        fact('Availability & delivery', item.availabilityCompatibility);
        fact('Verified reviews', item.verifiedReviewCount ? `${item.verifiedRating.toFixed(1)} / 5 from ${item.verifiedReviewCount} review(s)` : 'No verified reviews yet');
        fact('Completed projects', String(item.completedProjects));
        if (item.hourlyRate != null) fact('Listed hourly rate', `${item.hourlyRate.toFixed(2)} per hour; project total needs a quote`);
        if (item.relevantExperience) fact('Profile experience', item.relevantExperience);
        if (item.relevantPortfolio.length) fact('Portfolio examples to review', item.relevantPortfolio.join(' · '));
        article.append(facts);
        if (item.uncertainties.length) {
            const details = element('details', null, 'recommendation-uncertainties');
            details.append(element('summary', `Confirm before hiring (${item.uncertainties.length})`));
            const list = element('ul'); item.uncertainties.forEach(gap => list.append(element('li', gap))); details.append(list); article.append(details);
        }
        const actions = element('div', null, 'job-card-actions');
        const profile = element('a', 'View profile', 'jobs-button jobs-button-secondary');
        profile.href = `/Freelancers/Details/${item.freelancerId}`; actions.append(profile);
        if (item.serviceId != null) { const service = element('a', 'View service', 'jobs-text-link'); service.href = `/Services/Details/${item.serviceId}`; actions.append(service); }
        if (item.hasProposal) {
            const proposal = element('a', 'Review proposal', 'jobs-button'); proposal.href = `/Jobs/Details/${jobId}`; actions.append(proposal);
        } else {
            const invite = element('button', item.invited ? 'Invitation sent' : 'Invite to submit a proposal', 'jobs-button');
            invite.type = 'button'; invite.disabled = item.invited;
            invite.addEventListener('click', async () => {
                if (dirty) { showError('Save your edited requirements before inviting a freelancer.'); return; }
                invite.disabled = true; invite.textContent = 'Sending invitation…'; error.hidden = true;
                try { const data = await post('Invite', { freelancerId: item.freelancerId }); status.textContent = data.message; invite.textContent = 'Invitation sent'; }
                catch (failure) { showError(failure.message); invite.disabled = false; invite.textContent = 'Retry invitation'; }
            });
            actions.append(invite);
        }
        article.append(actions); return article;
    }
    async function load() {
        if (pending) return;
        if (dirty || root.dataset.autoload !== 'true') { showError('Save your project requirements before refreshing matches.'); return; }
        pending = true; refresh.disabled = true; root.setAttribute('aria-busy', 'true'); error.hidden = true;
        results.replaceChildren(); status.textContent = 'Finding freelancers who fit your project…';
        try {
            const data = await post('Results');
            status.textContent = `${data.notice} ${data.eligibleCount} eligible freelancer(s).`;
            if (!data.freelancers.length) {
                const empty = element('div', null, 'jobs-empty'); empty.append(element('h3', 'No matches for these requirements'), element('p', 'Try a broader category, fewer required skills, or a more flexible budget and deadline.'));
                const reasons = element('ul'); Object.entries(data.exclusions).forEach(([reason, count]) => reasons.append(element('li', `${reason}: ${count}`))); empty.append(reasons); results.append(empty);
            } else data.freelancers.forEach((item, index) => results.append(card(item, index)));
        } catch (failure) { status.textContent = 'Matches could not be loaded.'; showError(failure.message); }
        finally { pending = false; refresh.disabled = false; root.setAttribute('aria-busy', 'false'); }
    }
    refresh.addEventListener('click', load);
    if (root.dataset.autoload === 'true') load();
})();
