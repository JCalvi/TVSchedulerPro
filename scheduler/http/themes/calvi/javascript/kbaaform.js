function Initialize() {
    keyboardForm({
        startBuffer: numberField('startBuffer', 1, 59),
        endBuffer: numberField('endBuffer', 5, 400),
        ...captureFields(true),
        postTask: choice('postTask'),
        filenamePatterns: choice('filenamePatterns'),
        capturePaths: choice('capturePaths')
    }, 'startBuffer', v => {
        submitKeyboardForm({
            startbuffer: v.startBuffer, endbuffer: v.endBuffer, captype: v.captype,
            autoDel: v.autoDel, keepFor: v.keepfor, task: v.postTask,
            filenamePatterns: v.filenamePatterns, capPath: v.capturePaths,
            index, start, show, url: referrer
        });
    }, () => location.assign(referrer));
}
