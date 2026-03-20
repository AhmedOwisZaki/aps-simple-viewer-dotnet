import { initViewer, loadModel } from './viewer.js';

initViewer(document.getElementById('preview')).then(viewer => {
    const urn = window.location.hash?.substring(1);
    setupModelSelection(viewer, urn);
    setupModelUpload(viewer);
    setupDesignAutomation(viewer);
});

async function setupDesignAutomation(viewer) {
    const insertBtn = document.getElementById('insert-dxf');
    const newRevitBtn = document.getElementById('new-revit');
    const dxfInput = document.getElementById('dxf-input');

    const deleteBtn = document.getElementById('delete-model');
    deleteBtn.onclick = async () => {
        const urn = window.location.hash?.substring(1);
        if (!urn) {
            alert('Please select a model to delete.');
            return;
        }

        if (!confirm('Are you sure you want to delete this model? This cannot be undone.')) {
            return;
        }

        deleteBtn.setAttribute('disabled', 'true');
        showNotification(`Deleting model...`);
        try {
            const resp = await fetch(`/api/models/${urn}`, { method: 'DELETE' });
            if (!resp.ok) throw new Error(await resp.text());

            showNotification(`Model deleted.`);
            window.location.hash = '';
            setupModelSelection(viewer, null); // Refresh list
        } catch (err) {
            alert(`Could not delete model. ${err.message}`);
            console.error(err);
        } finally {
            deleteBtn.removeAttribute('disabled');
            setTimeout(clearNotification, 2000);
        }
    };

    insertBtn.onclick = () => {
        if (!window.location.hash) {
            alert('Please select a model first.');
            return;
        }
        dxfInput.dataset.mode = 'insert';
        dxfInput.click();
    };

    newRevitBtn.onclick = () => {
        dxfInput.dataset.mode = 'new';
        dxfInput.click();
    };

    const downloadBtn = document.getElementById('download-model');
    downloadBtn.onclick = async () => {
        const urn = window.location.hash?.substring(1);
        if (!urn) {
            alert('Please select a model to download.');
            return;
        }

        downloadBtn.setAttribute('disabled', 'true');
        showNotification(`Preparing download...`);
        try {
            const resp = await fetch(`/api/models/${urn}/download`);
            if (!resp.ok) throw new Error(await resp.text());

            // Get filename from Content-Disposition header if available, or fallback
            // But since the backend forces .rvt, we can just use the name we want or rely on browser.
            // Best is to use the blob and a specific name.

            const blob = await resp.blob();
            const url = window.URL.createObjectURL(blob);

            // Infer filename from UI or header
            const dropdown = document.getElementById('models');
            const selectedOption = dropdown.options[dropdown.selectedIndex];
            let fileName = selectedOption ? selectedOption.text : 'model.rvt';
            fileName = fileName.replace(/\.[^/.]+$/, "") + ".rvt";

            const a = document.createElement('a');
            a.href = url;
            a.download = fileName;
            document.body.appendChild(a);
            a.click();
            document.body.removeChild(a);
            window.URL.revokeObjectURL(url);

            showNotification(`Download started for ${fileName}.`);
        } catch (err) {
            alert(`Could not download model. ${err.message}`);
            console.error(err);
        } finally {
            downloadBtn.removeAttribute('disabled');
            setTimeout(clearNotification, 2000);
        }
    };

    dxfInput.onchange = async () => {
        if (!dxfInput.files.length) return;
        const file = dxfInput.files[0];
        const mode = dxfInput.dataset.mode;
        const urn = window.location.hash.substring(1);

        let newName = '';
        let baseModelUrn = '';

        if (mode === 'new') {
            // Check if a model is selected to use as template
            if (!urn) {
                alert('Please select a base Revit model first to use as a template.');
                return;
            }

            const dropdown = document.getElementById('models');
            const selectedOption = dropdown.options[dropdown.selectedIndex];
            const templateName = selectedOption ? selectedOption.text : 'selected model';

            if (!confirm(`Use "${templateName}" as the template for the new model?`)) {
                return;
            }

            baseModelUrn = urn;
            newName = prompt('Please enter a name for the new Revit file:', file.name.replace('.dxf', ''));
            if (newName === null) return; // Cancelled
        }

        const data = new FormData();
        data.append('dxfFile', file);
        if (mode === 'insert') {
            data.append('urn', urn);
        } else {
            data.append('newName', newName);
            data.append('baseModelUrn', baseModelUrn);
        }

        const endpoint = mode === 'insert' ? '/api/designautomation/insert-dxf' : '/api/designautomation/new-revit-from-dxf';

        insertBtn.setAttribute('disabled', 'true');
        newRevitBtn.setAttribute('disabled', 'true');
        showNotification(`Processing DXF <em>${file.name}</em>...`);

        try {
            const resp = await fetch(endpoint, { method: 'POST', body: data });
            if (!resp.ok) {
                throw new Error(await resp.text());
            }
            const { workItemId, outputKey, message } = await resp.json();

            if (workItemId) {
                showNotification(`WorkItem <em>${workItemId}</em> submitted. Polling status...`);
                // Poll for status
                pollWorkItemStatus(workItemId, outputKey, viewer);
            } else {
                showNotification(message || `Done!`);
                await setupModelSelection(viewer);
                setTimeout(clearNotification, 5000);
            }
        } catch (err) {
            alert(`Error: ${err.message}`);
            console.error(err);
            clearNotification();
        } finally {
            insertBtn.removeAttribute('disabled');
            newRevitBtn.removeAttribute('disabled');
            dxfInput.value = '';
        }
    };
}

async function pollWorkItemStatus(id, outputKey, viewer) {
    try {
        const resp = await fetch(`/api/designautomation/status/${id}`);
        if (!resp.ok) throw new Error(await resp.text());
        const status = await resp.json();

        showNotification(`Design Automation: <strong>${status.status}</strong>...`);

        if (status.status === 'success') {
            showNotification(`Success! Refreshing model list...`);
            // The output is in the bucket with name outputKey. 
            // We need to refresh the list so it can be selected/translated.
            await setupModelSelection(viewer);
            setTimeout(clearNotification, 5000);
            return;
        }

        if (status.status === 'failed' || status.status === 'cancelled') {
            showNotification(`Job ${status.status}. Check server logs for details.`);
            setTimeout(clearNotification, 5000);
            return;
        }

        // Continue polling
        setTimeout(pollWorkItemStatus, 2000, id, outputKey, viewer);
    } catch (err) {
        console.error('Polling error:', err);
        showNotification(`Polling error: ${err.message}`);
    }
}

async function setupModelSelection(viewer, selectedUrn) {
    const dropdown = document.getElementById('models');
    dropdown.innerHTML = '';
    try {
        const resp = await fetch('/api/models');
        if (!resp.ok) {
            throw new Error(await resp.text());
        }
        const models = await resp.json();
        dropdown.innerHTML = models.map(model => `<option value=${model.urn} ${model.urn === selectedUrn ? 'selected' : ''}>${model.name}</option>`).join('\n');
        dropdown.onchange = () => onModelSelected(viewer, dropdown.value);
        if (dropdown.value) {
            onModelSelected(viewer, dropdown.value);
        }
    } catch (err) {
        alert('Could not list models. See the console for more details.');
        console.error(err);
    }
}

async function setupModelUpload(viewer) {
    const upload = document.getElementById('upload');
    const input = document.getElementById('input');
    const models = document.getElementById('models');
    upload.onclick = () => input.click();
    input.onchange = async () => {
        const file = input.files[0];
        let data = new FormData();
        data.append('model-file', file);
        if (file.name.endsWith('.zip')) { // When uploading a zip file, ask for the main design file in the archive
            const entrypoint = window.prompt('Please enter the filename of the main design inside the archive.');
            data.append('model-zip-entrypoint', entrypoint);
        }
        upload.setAttribute('disabled', 'true');
        models.setAttribute('disabled', 'true');
        showNotification(`Uploading model <em>${file.name}</em>. Do not reload the page.`);
        try {
            const resp = await fetch('/api/models', { method: 'POST', body: data });
            if (!resp.ok) {
                throw new Error(await resp.text());
            }
            const model = await resp.json();
            setupModelSelection(viewer, model.urn);
        } catch (err) {
            alert(`Could not upload model ${file.name}. See the console for more details.`);
            console.error(err);
        } finally {
            clearNotification();
            upload.removeAttribute('disabled');
            models.removeAttribute('disabled');
            input.value = '';
        }
    };
}

async function onModelSelected(viewer, urn) {
    if (window.onModelSelectedTimeout) {
        clearTimeout(window.onModelSelectedTimeout);
        delete window.onModelSelectedTimeout;
    }
    window.location.hash = urn;
    try {
        const resp = await fetch(`/api/models/${urn}/status`);
        if (!resp.ok) {
            throw new Error(await resp.text());
        }
        const status = await resp.json();
        switch (status.status) {
            case 'n/a':
                showNotification(`Model has not been translated.`);
                break;
            case 'inprogress':
                showNotification(`Model is being translated (${status.progress})...`);
                window.onModelSelectedTimeout = setTimeout(onModelSelected, 5000, viewer, urn);
                break;
            case 'failed':
                showNotification(`Translation failed. <ul>${status.messages.map(msg => `<li>${JSON.stringify(msg)}</li>`).join('')}</ul>`);
                break;
            default:
                clearNotification();
                loadModel(viewer, urn);
                break;
        }
    } catch (err) {
        alert('Could not load model. See the console for more details.');
        console.error(err);
    }
}

function showNotification(message) {
    const overlay = document.getElementById('overlay');
    overlay.innerHTML = `<div class="notification">${message}</div>`;
    overlay.style.display = 'flex';
}

function clearNotification() {
    const overlay = document.getElementById('overlay');
    overlay.innerHTML = '';
    overlay.style.display = 'none';
}
