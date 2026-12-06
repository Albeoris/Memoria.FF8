module.exports = async function findBridgeValidation({ github, context, core, rid, requestedRun = '' }) {
    const branch = 'codex/distribution-validation/bridge';
    const repo = context.repo;
    let runs;
    if (requestedRun) {
        if (!/^[1-9][0-9]*$/.test(requestedRun)) {
            throw new Error('The bridge workflow run ID must be numeric.');
        }
        const { data } = await github.rest.actions.getWorkflowRun({ ...repo, run_id: Number(requestedRun) });
        runs = [data];
    } else {
        const { data } = await github.rest.actions.listWorkflowRuns({
            ...repo, workflow_id: 'build.yml', branch, status: 'success', per_page: 10
        });
        runs = data.workflow_runs;
    }
    for (const run of runs) {
        if (run.path !== '.github/workflows/build.yml' || run.head_branch !== branch || run.conclusion !== 'success' ||
            !['push', 'workflow_dispatch'].includes(run.event) || run.head_sha === context.sha || !/^[0-9a-f]{40}$/.test(run.head_sha) ||
            run.head_repository?.full_name?.toLowerCase() !== `${repo.owner}/${repo.repo}`.toLowerCase()) {
            continue;
        }
        const artifacts = await github.paginate(github.rest.actions.listWorkflowRunArtifacts, { ...repo, run_id: run.id, per_page: 100 });
        const packageName = new RegExp(`^Memoria-FF8-${rid}-[0-9a-f]{16}$`);
        const matches = artifacts.filter(artifact => !artifact.expired && packageName.test(artifact.name));
        if (matches.length !== 1) {
            continue;
        }
        core.setOutput('artifact-name', matches[0].name);
        core.setOutput('run-id', String(run.id));
        core.setOutput('source', run.head_sha);
        return;
    }
    if (requestedRun) {
        throw new Error('The requested run has no verified bridge artifact for this RID from a distinct source.');
    }
};
