function Initialize() {
    keyboardForm({
        back: {},
        name: {value: () => ''},
        type: choice('type'),
        channel: choice('channel'),
        category: choice('category')
    }, 'back', v => {
        submitKeyboardForm({name: v.name, type: v.type, chan: v.channel, cat: v.category, start, show});
    }, () => location.assign('/servlet/ApplyTransformRes?xml=root&xsl=kb-buttons&start=' + start + '&show=' + show), 'type');
}
