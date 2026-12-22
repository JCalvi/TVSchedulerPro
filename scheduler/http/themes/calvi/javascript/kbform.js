function Initialize() {
    const title = document.getElementById('name').textContent;
    if (!title) document.getElementById('name').textContent = 'N/A';
    const repeats = ['Once', 'Daily', 'Weekly', 'Monthly', 'WeekDay', 'EPG'];
    keyboardForm({
        name: {value: () => title},
        hour: numberField('hour', 1, 23),
        min: numberField('min', 5, 55),
        duration: numberField('duration', 5, 400),
        channel: choice('channel'),
        type: choice('type', repeats, repeats.map((_, i) => String(i))),
        ...captureFields(false),
        namePattern: choice('namePattern'),
        capturePath: choice('capturePath'),
        postTask: choice('postTask')
    }, 'hour', ({capturePath, postTask, ...values}) => {
        submitKeyboardForm({...values, capPath: capturePath, task: postTask, month, day, year, id, index});
    }, jumpBack, 'name');
    document.title = 'page ready';
}
