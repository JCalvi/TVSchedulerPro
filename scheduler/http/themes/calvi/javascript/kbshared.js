// Both keyboard themes use the same field IDs and indexed options from the XSL.
function choice(id, labels, values) {
    const cell = document.getElementById(id);
    if (!labels) {
        labels = [];
        values = [];
        for (let i = 0; cell.hasAttribute('option_' + i); i++) {
            const label = cell.getAttribute('option_' + i);
            labels.push(label);
            values.push(cell.getAttribute('value_' + i) ?? label);
        }
    }
    let index = Math.max(0, values.indexOf(cell.getAttribute('value')));
    return {
        value: () => values[index] ?? '',
        change(delta) {
            if (!labels.length) return;
            index = (index + delta + labels.length) % labels.length;
            showValue(cell, labels[index]);
        }
    };
}

function showValue(cell, text) {
    const span = document.createElement('span');
    span.className = 'solidText';
    span.textContent = text;
    cell.replaceChildren(span);
}

function numberField(id, step, max, suffix = '') {
    const cell = document.getElementById(id);
    let value = Number(cell.getAttribute('value'));
    return {
        value: () => value,
        change(delta) {
            // Preserve a loaded minute of 56–59 until the user edits it.
            const limit = id === 'min' && !delta ? 59 : max;
            value = Math.max(0, Math.min(limit, value + delta * step));
            showValue(cell, suffix ? value + suffix : String(value).padStart(2, '0'));
        }
    };
}

function captureFields(auto) {
    const flags = ['False', 'True'];
    return {
        captype: choice('captype'),
        autoDel: choice('autoDel', flags, auto ? flags : ['0', '1']),
        keepfor: numberField('keepfor', 1, 60, ' days')
    };
}

function submitKeyboardForm(values) {
    const form = document.forms.namedItem('data');
    for (const [key, value] of Object.entries(values)) {
        form.elements.namedItem(key).value = value;
    }
    form.submit();
}

function keyboardForm(fields, initial, submit, back, afterName) {
    const ids = Object.keys(fields);
    let selected = initial;
    let editKey = null;
    function select(id) {
        document.getElementById(selected).className = 'FormInput';
        selected = id;
        document.getElementById(id).className = 'FormInputSelected';
    }
    for (const field of Object.values(fields)) field.change?.(0);
    select(initial);
    document.addEventListener('keydown', event => {
        const key = event.key;
        if (!['ArrowUp','ArrowDown','ArrowLeft','ArrowRight','Enter','Home','Escape'].includes(key)) return;
        event.preventDefault();
        if (editKey) return editKey(key);
        if (key === 'Home' || key === 'Escape') return back();
        if (key === 'ArrowUp' || key === 'ArrowDown') {
            const next = ids.indexOf(selected) + (key === 'ArrowUp' ? -1 : 1);
            return select(ids[(next + ids.length) % ids.length]);
        }
        if (key !== 'Enter') return fields[selected].change?.(key === 'ArrowRight' ? 1 : -1);
        if (selected === 'back') return back();
        if (selected === 'name') {
            editKey = openKeyboard(fields.name.value(), text => {
                editKey = null;
                if (text === undefined) return;
                fields.name.value = () => text;
                document.getElementById('name').textContent = text;
                select(afterName);
            });
            return;
        }
        const values = {};
        for (const id of ids) if (fields[id].value) values[id] = fields[id].value();
        submit(values);
    });
}

function openKeyboard(text, close) {
    const panel = document.getElementById('keyboard');
    const display = document.getElementById('keyboardtext');
    let x = 0, y = 0;
    const keyCell = () => document.getElementById(x + '-' + y);
    display.textContent = text;
    panel.style.left = (document.body.clientWidth - panel.clientWidth) / 2 + 'px';
    panel.style.top = (document.body.clientHeight - panel.clientHeight) / 2 + 'px';
    panel.style.visibility = 'visible';
    keyCell().className = 'FormInputSelected';
    return key => {
        const cell = keyCell();
        const value = cell.getAttribute('value');
        cell.className = 'FormInput';
        if (key === 'Escape' || key === 'Home' || (key === 'Enter' && value === 'ok')) {
            panel.style.visibility = 'hidden';
            close(key === 'Enter' ? text : undefined);
            return;
        }
        if (key === 'Enter') {
            text = value === '<' ? text.slice(0, -1) : text + value;
            display.textContent = text;
        }
        if (key === 'ArrowDown') y = Math.min(4, y + 1);
        if (key === 'ArrowUp') y = Math.max(0, y - 1);
        if (key === 'ArrowRight') x = Math.min(9, x + 1);
        if (key === 'ArrowLeft') x = Math.max(0, x - 1);
        if (y === 4) x = 0; // OK spans the entire last row.
        keyCell().className = 'FormInputSelected';
    };
}
