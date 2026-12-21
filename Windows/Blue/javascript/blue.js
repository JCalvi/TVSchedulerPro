// Shared by the Windows desktop pages. The remote-control themes own their layout.
(() => {
  const body = document.body
  const path = location.pathname
  const action = new URLSearchParams(location.search).get('action')
  const settingIcon=name=>name.endsWith('.svg')?'/images/modern/'+name:'/images/'+name+'.png'
  const find = s => document.querySelector(s)
  const login = !find('meta[name=recorder]')
  const popup = window.opener && window.name === 'popup'
  const guide = path.endsWith('/EpgDataRes') && action === '12'
  const remote = location.protocol === 'https:'
  const access = find('meta[name=web-access]')?.content
  const admin = !remote || access === 'WWW'
  const settings = path === '/settings.html'
  const legacy = !find('main') && !guide && !login
  if (legacy) body.classList.add('legacy')
  if (guide) body.classList.add('guide')
  if (popup) body.classList.add('popup')
  if (login) body.classList.add('signin')
  const pages = [
    ['Home','home','/'],
    ['Schedules','schedule','/servlet/ScheduleDataRes'],
    ['Now & Next','now_next','/servlet/EpgDataRes?action=now'],
    ['Guide','epg','/servlet/EpgDataRes?action=12&scrollto=-1'],
    ['Search','search','/servlet/EpgDataRes?action=22']
  ]
  if (!remote || access && access[1]!=='-') pages.push(['Recordings','ManageFiles',remote ? '/servlet/RemoteRecordings' : '/servlet/FileManagementDataRes'])
  if (admin || access?.[2]==='R') pages.push(['Settings','settings','/settings.html'])
  const active = path === '/' ? 0 : /ScheduleDataRes|ArchiveDataRes/.test(path) ? 1 :
    path.endsWith('/EpgDataRes') && action === 'now' ? 2 :
    guide || path.endsWith('/EpgDataRes') && action === '06' ? 3 :
    path.endsWith('/EpgDataRes') && action === '22' ? 4 :
    path.endsWith('/FileManagementDataRes') || path.endsWith('/RemoteRecordings') ? 5 : 6

  // Keep the original forms in place. Reparenting legacy table forms can break
  // the association between controls and their submit buttons.
  if (legacy || login) {
    for (const e of document.querySelectorAll('.pageTitle,img[src="/images/logo.png"],a[href="/"],a[href="/settings.html"]')) {
      if (e.matches('.pageTitle') && !/TV Scheduler Pro/i.test(e.textContent)) continue
      if (e.matches('a') && !e.querySelector('img') && !/^(System|Home)$/i.test(e.textContent.trim())) continue
      e.remove()
    }
    document.querySelectorAll('body > center > br,body > br').forEach(e=>e.remove())
  }
  if (settings && admin) {
    const groups = document.createElement('main')
    groups.innerHTML='<div class="bar pageHeading"><h1>System Options and Settings</h1></div><div class="grid"></div>'
    const table = find('center table')
    for (const title of table.querySelectorAll('td > img + .areaTitle')) {
      const cell=title.parentElement
      const list=cell.parentElement.nextElementSibling?.cells[cell.cellIndex]
      if (!list) continue
      const section=document.createElement('section')
      section.innerHTML='<div class="band"><h2></h2></div>'
      section.querySelector('h2').append(cell.querySelector('img'),title.textContent)
      for (const link of list.querySelectorAll('a')) {
        link.className='setting'
        const label=link.textContent.trim()
        const linkIcons={'Select Devices':'plug.svg','Channel Settings':'broadcast.svg','Capture Paths and Names':'capture','Manage Captured Files':'filmstrip.svg','Auto Delete List':'auto-delete','Watch List':'watch','EPG Auto-Add List':'calendar-add.svg','EPG Match Lists':'log','Run Auto-Add Scan':'scan.svg','Auto-Add Conflicts':'exclaim','ReLoad EPG Data':'reload','EPG Data Source Settings':'feed.svg','Channel Mapping':'showchildren','EPG Data Report':'chart.svg','Edit Tasks':'edit','Show Active Tasks':'play','Email Notifications':'email','General Options':'general','System Info':'system-info','Settings and Options Backup':'backup','Settings Backup':'backup','Theme & Appearance':'palette.svg'}
        const icon=linkIcons[label]
        if(label==='EPG Data Source Settings')link.setAttribute('aria-label','EPG Sources')
        const span=document.createElement('span');span.className='settingLabel'
        if(icon){const image=document.createElement('img');image.alt='';image.src=settingIcon(icon);span.append(image)}
        span.append(label==='EPG Data Source Settings'?'EPG Sources':label==='Settings and Options Backup'?'Settings Backup':label);link.replaceChildren(span)
        section.append(link)
        if(label==='Auto Delete List'){
          if(!remote){
            const playback=document.createElement('a')
            playback.className='setting'
            playback.setAttribute('aria-label','Remote Playback')
            playback.href='/servlet/SystemDataRes?action=playback'
            playback.innerHTML='<span class="settingLabel"><img src="/images/modern/cast.svg" alt="">Remote Playback</span>'
            section.append(playback)
          }
          const network=document.createElement('a')
          network.className='setting'
          network.href='/servlet/SystemDataRes?action=network'
          network.innerHTML='<span class="settingLabel"><img src="/images/modern/network.svg" alt="">Network Access</span>'
          section.append(network)
        }
      }
      groups.lastElementChild.append(section)
    }
    if (groups.lastElementChild.children.length) {
      body.classList.remove('legacy')
      find('center').replaceWith(groups)
    }
  }
  if (guide && find('#mainDiv')) {
    // Fit the Calvi grid below the header without moving the timers.
    const pane=find('#mainDiv')
    function fit(){
      pane.style.height=Math.max(160,innerHeight-pane.getBoundingClientRect().top)+'px'
    }
    window.addEventListener('load',fit)
    window.addEventListener('resize',fit)
    new ResizeObserver(fit).observe(find('#mainTable'))
  }
  const head=document.createElement('header')
  head.innerHTML=`<svg viewBox="0 0 1500 160" preserveAspectRatio="none" aria-hidden="true"><g fill="none" stroke="#c8e6ff"><path d="M-30 10Q400 215 810 97T1580 60" stroke-width="54" opacity=".085"/><path d="M-30 -20Q400 200 810 83T1580 46" opacity=".32"/><path d="M-30 117Q310 -4 750 100T1510 12" opacity=".19" stroke-width="2"/><circle cx="1260" cy="124" r="240" opacity=".1" stroke-width="32" stroke-dasharray="2 10"/><circle cx="1260" cy="124" r="257" opacity=".13"/></g></svg><div class="wrap"><div class="clock"></div>
    <a href="/" class="brand"><img src="/images/logo.png" alt="">TV Scheduler Pro</a>
    <div class="live"><span class="dot"></span>Recorder online<small></small></div></div>`
  body.prepend(head)
  const date = new Intl.DateTimeFormat('en-AU',{dateStyle:'full'})
  const time = new Intl.DateTimeFormat('en-AU',{timeStyle:'short'})
  function tick(){
    const now=new Date()
    head.querySelector('.clock').innerHTML=time.format(now)+'<small>'+date.format(now)+'</small>'
  }
  tick()
  setInterval(tick,15000)
  const nav=document.createElement('nav')
  nav.setAttribute('aria-label','Main')
  if (!login && !popup) {
    head.querySelector('.live small').textContent=find('meta[name=recorder]').content
    pages.forEach(([name,image,url],i)=>{
      if (name==='Schedules' && access?.[0]==='-')return
      const a=document.createElement('a')
      a.href=url
      a.innerHTML='<img alt="" src="/images/'+image+'.png">'
      a.append(name)
      if((name==='Settings'?6:i)===active){a.className='sel';a.setAttribute('aria-current','page')}
      nav.append(a)
    })
    nav.insertAdjacentHTML('beforeend',`<div class="tools">
      <button type="button" aria-pressed="false">Compact</button>
      <select aria-label="Colour scheme">
        <optgroup label="Classic">
          <option value="">Classic Light</option><option value="blue">Classic Blue</option><option value="dark">Classic Dark</option>
        </optgroup>
        <optgroup label="Modern">
          <option value="modern" selected>Modern Light</option><option value="modern-blue">Modern Blue</option><option value="modern-dark">Modern Dark</option>
        </optgroup>
      </select></div>`)
    if (access && !access.includes('W')) {
      const note=document.createElement('small')
      note.textContent='Read only'
      nav.querySelector('.tools').prepend(note)
    }
    head.after(nav)
    if(path!=='/'){
      const old=Array.from(document.querySelectorAll('a[href]')).find(a=>
        a.querySelector('img[src="/images/back.png"]') && a.origin===location.origin && !a.querySelector('table,form'))
      let parent=active===6 && !settings && admin ? '/settings.html' : '/'
      if(active===1 && path+location.search!==pages[1][2])parent=pages[1][2]
      if(path.endsWith('/EpgAutoAddDataRes') && action==='33')parent=path+'?action=36'
      if(path.endsWith('/SystemDataRes')){
        const target={'31':'27','40':'','22':'08','43':'41'}[action]
        if(target!==undefined)parent=path+(target?'?action='+target:'')
      }
      if(path.endsWith('/EpgDataRes') && action==='04' && new URLSearchParams(location.search).has('edit'))parent=path+'?action=04'
      const back=document.createElement('a')
      back.className='pageBack'
      back.href=old?.href || parent
      back.textContent=old?.textContent.trim() || 'Back'
      old?.remove()
      nav.after(back)
    }
  } else head.querySelector('.live').remove()
  for(const img of document.images){
    const match=/^\/images\/(add|up01|down01|now_next)\.png$/i.exec(img.getAttribute('src'))
    if(!match)continue
    img.width=img.height=23
    img.classList.add('actionIcon')
  }

  // Normalize legacy desktop screens without moving their form controls.
  if(legacy && !settings && !popup){
    const center=find('body > center')
    if(center){
      const auto=path.endsWith('/EpgAutoAddDataRes'),sys=path.endsWith('/SystemDataRes'),epg=path.endsWith('/EpgDataRes'),channels=path.endsWith('/ChannelDataRes')
      const norm=s=>s.trim().replace(/\s+/g,' ')
      const routeTitle=sys?({'':'System Info','02':'General Options','playback':'Remote Playback','04':'Device Selection','06':'Auto Delete List','08':'Tasks','19':'Theme & Appearance','41':'Email Notifications','45':'Settings Backup'}[action||'']):
        auto?({'01':'Current Auto-Add List','03':'Auto-Add Options','14':'Auto-Add Options','33':'Edit Watch List','36':'Watch List','25':'Auto-Add Conflicts'}[action||'01']):
        epg?({'02':'EPG Data Report','16':'EPG Sources','22':'Quick Search the EPG'}[action]):channels&&find('table.channelList')?'Channel List':
        path.endsWith('/FileManagementDataRes')?'Recorded Files':null
      const candidate=center.querySelector('h1,.areaHeading .areaTitle,:scope > .areaTitle,:scope > p > .areaTitle,:scope > strong,:scope > p > strong')
      const name=routeTitle|| (candidate&&norm(candidate.textContent)) || (document.title!=='Timer Control'&&document.title!=='TV Scheduler Pro'?document.title:'')
      if(name){
        const heading=document.createElement('div');heading.className='legacyBar bar pageHeading'
        const h=document.createElement('h1');h.textContent=name;heading.append(h)
        const tools=document.createElement('div');tools.className='flex'
        for(const a of Array.from(center.querySelectorAll('a'))){
          if(!/^(Add New|Help|Auto-Scan|Add Custom|Re-Scan A\/V PID.s)$/i.test(norm(a.textContent)))continue
          if(auto && (!action || action==='01') && norm(a.textContent)==='Help'){
            const help=document.createElement('button')
            help.type='button'
            help.className='helpIcon'
            help.setAttribute('aria-label','Auto-Add help')
            help.innerHTML='<img src="/images/help.png" alt="" width="24" height="24">'
            help.onclick=()=>window.showHelp('AutoAddSystem')
            tools.prepend(help)
            a.remove()
            continue
          }
          a.className='tool'+(/Add/.test(a.textContent)?' primary':'')
          const img=a.querySelector('img')
          if(img){
            if(/Add/.test(a.textContent))img.src='/images/add.png'
            else if(/Scan/i.test(a.textContent))img.src='/images/reload.png'
            img.width=img.height=23
          }
          tools.append(a)
        }
        heading.append(tools);center.before(heading);center.classList.add('desktopList')
        const names=new Set([name,sys&&action==='06'?'System Auto Deletable Files':'',sys&&action==='04'?'Device Selection':''])
        for(const label of center.querySelectorAll('h1,.areaTitle,strong,b')){
          if(names.has(norm(label.textContent)) && !label.closest('a') && !label.querySelector('input,select,button'))label.remove()
        }
        if(channels||auto&&(!action||action==='01')){
          const table=center.querySelector('table')
          const first=table?.rows[0]
          if(first&&first.querySelector('table')&&!first.querySelector('input,select,form'))first.remove()
        }
        const isForm=sys&&['02','playback','41','45','19','08'].includes(action)||epg&&['16','22'].includes(action)||auto&&['03','14'].includes(action)
        if(isForm)center.classList.add('formPage')
        if(sys&&action==='08')center.classList.add('taskPage')
        if(epg&&action==='16')center.classList.add('sourcePage')
        if(epg&&action==='22')center.classList.add('searchPage')
        for(const table of center.querySelectorAll('table')){
          // Layout-only wrappers must not impose their original fixed widths.
          table.classList.add('desktopTable')
          if(!table.querySelector('table')){
            table.classList.add('leafTable')
            if(table.closest('form')&&table.querySelector('input:not([type=hidden]),select,textarea'))table.classList.add('formFields')
            for(const tr of table.rows){
              if(tr.cells.length===1 && tr.cells[0].colSpan>1 && tr.cells[0].querySelector('strong,.areaTitle')&&!tr.cells[0].querySelector('input,select,form,button')){
                tr.cells[0].classList.add('groupLabel')
              }
            }
          }
        }
        for(const td of center.querySelectorAll('td')){
          if(td.style.border&&td.querySelector(':scope > .areaTitle'))td.classList.add('groupLabel')
        }
      }
    }
  }
  // Apply the same banner to future desktop page titles as well.
  if(!login && !popup && !guide){
    const main=find('main')
    const title=main?.querySelector(':scope > h1, :scope > .bar > h1, :scope > .pageHeading > h1')
    if(title){
      if(title.parentElement===main){
        const banner=document.createElement('div')
        banner.className='bar pageHeading'
        title.before(banner)
        banner.append(title)
      }else title.parentElement.classList.add('bar','pageHeading')
    }
  }
  // All list transfer links use one unboxed, bottom-right footer.
  // Move the existing links, preserving href, event handlers and permissions.
  if(!login && !popup && !guide){
    const content=find('main')||find('body > center.desktopList')
    if(content){
      const links=Array.from(content.querySelectorAll('a[href]')).filter(a=>
        /^(Export|Import)$/i.test(a.textContent.trim()) &&
        a.querySelector('img[src="/images/export.png"],img[src="/images/import.png"]'))
      if(links.length===2 && links.some(a=>/^Export$/i.test(a.textContent.trim())) && links.some(a=>/^Import$/i.test(a.textContent.trim()))){
        const old=links[0].closest('.endTools,.transferFooter')
        const row=links[0].closest('tr')
        const dedicated=row && links.every(a=>row.contains(a)) && /^(Export\s*Import|Import\s*Export)$/i.test(row.textContent.trim()) && !row.querySelector('input,select,button,form')
        const footer=document.createElement('div');footer.className='transferFooter'
        for(const a of links.sort((a,b)=>Number(a.textContent.trim()==='Import')-Number(b.textContent.trim()==='Import'))){
          a.className='transferLink';footer.append(a)
        }
        if(old){old.replaceWith(footer)}
        else{
          if(dedicated)row.remove()
          content.append(footer)
        }
      }
    }
    // The XMLTV uploader is a separate operation, not a settings submit.
    // Give both their own explicit, aligned form footer without changing ownership.
    for(const form of document.querySelectorAll('form.xmltvUpload')){
      form.classList.add('formFooter','uploadFooter')
    }
  }
  // Reserve arrow slots consistently in legacy action cells, including
  // boundary rows which omit an unavailable move action.
  for(const cell of document.querySelectorAll('td')){
    if(cell.querySelector('td'))continue
    const links=Array.from(cell.querySelectorAll(':scope > a')).filter(a=>a.querySelector('img') && !a.textContent.trim())
    const kind=a=>a.querySelector('img')?.getAttribute('src')?.match(/(up01|down01)\.png$/i)?.[1]?.toLowerCase()
    if(!links.length || links.length===1 && !links.some(kind))continue
    cell.classList.add('alignedActions')
    for(const a of links) a.classList.add('actionSlot')
    for(const k of links.some(kind)?['up01','down01']:[]){
      if(links.some(a=>kind(a)===k))continue
      const slot=document.createElement('span');slot.className='actionSlot';slot.setAttribute('aria-hidden','true')
      const down=links.find(a=>kind(a)==='down01')
      if(k==='up01' && down)down.before(slot)
      else links[links.length-1].after(slot)
    }
  }
  const sectionIcons={'Files & Paths':'files','EPG Lists':'auto_add','EPG Data Sources':'database.svg','System & Preferences':'processor.svg','Tasks':'checklist.svg','Devices and Channels':'cardsetup'}
  for(const h of document.querySelectorAll('main .grid .band h2')){
    const key=sectionIcons[h.textContent.trim().replace(/\s+/g,' ')]
    const image=h.querySelector('img')
    if(key && image){image.src=settingIcon(key);image.width=image.height=25}
  }
  for(const cell of document.querySelectorAll('td.alignedActions')){
    // Whitespace and legacy pipe separators must not alter fixed icon spacing.
    for(const node of Array.from(cell.childNodes)){
      if(node.nodeType===Node.TEXT_NODE && /^[\s|]*$/.test(node.textContent))node.remove()
    }
  }
  window.showHelp=name=>{
    const width=Math.min(screen.availWidth-24,680), height=Math.min(screen.availHeight-90,560)
    window.open('/docs/popup/'+encodeURIComponent(name)+'.html','help_popup',
      `width=${width},height=${height},scrollbars=yes,resizable=yes`)?.focus()
  }
  const allIPs=find('#allAddresses')
  if(allIPs){
    const choices=Array.from(document.querySelectorAll('.addressChoices input[name=address]'))
    function syncIPs(){
      const count=choices.filter(ip=>ip.checked).length
      allIPs.checked=count>0 && count===choices.length
      allIPs.indeterminate=count>0 && count<choices.length
      allIPs.disabled=choices.length===0
    }
    allIPs.onchange=()=>choices.forEach(ip=>ip.checked=allIPs.checked)
    choices.forEach(ip=>ip.onchange=syncIPs)
    window.addEventListener('pageshow',syncIPs)
    syncIPs()
  }
  const density=nav.querySelector('button'), scheme=nav.querySelector('select')
  function preferences(){
    let colour='modern',compact=false
    try {
      // The original light scheme deliberately stores an empty string.
      const saved=localStorage.getItem('tvsp-colour')
      if(['','blue','dark','modern','modern-blue','modern-dark'].includes(saved)) colour=saved
      compact=localStorage.getItem('tvsp-compact')==='1'
    } catch {}
    body.classList.toggle('modern',colour.startsWith('modern'))
    body.classList.toggle('dark',colour==='dark'||colour==='modern-blue'||colour==='modern-dark')
    body.classList.toggle('ocean',colour==='modern-blue')
    body.classList.toggle('blue',colour==='blue')
    body.classList.toggle('compact',compact)
    if(scheme) scheme.value=colour
    if(density) density.setAttribute('aria-pressed',String(compact))
    if(guide && find('#mainDiv') && typeof window.positionSchedules==='function' && document.readyState==='complete') window.positionSchedules()
  }
  preferences()
  window.addEventListener('storage',preferences)
  window.addEventListener('pageshow',preferences)
  if(scheme) scheme.onchange=()=>{localStorage.setItem('tvsp-colour',scheme.value);preferences()}
  if(density) density.onclick=()=>{localStorage.setItem('tvsp-compact',body.classList.contains('compact')?'0':'1');preferences()}

  // The guide, search results and Now & Next share a named window.
  // A reused window ignores window.open's size hints, so also fit on arrival.
  function openProgramme(url){
    const width=Math.min(680,screen.availWidth-32)
    const height=Math.min(580,screen.availHeight-110)
    const left=Math.round((screen.availLeft||0)+(screen.availWidth-width)/2)
    const top=Math.round((screen.availTop||0)+(screen.availHeight-height-80)/2)
    const win=window.open(url,'popup','popup=yes,scrollbars=yes,resizable=yes,width='+width+',height='+height+',left='+left+',top='+top)
    if(win)win.focus()
    return win
  }
  if(typeof window.showTitle==='function')window.showTitle=openProgramme
  if(typeof window.openDetails==='function')window.openDetails=openProgramme

  if(popup && path.endsWith('/EpgDataRes') && action==='06'){
    const panel=find('body > table')
    if(panel){
      body.classList.add('programmeDetails')
      document.title='Programme details'
      // Measure the panel, not a document stretched to 100vh. Edge reports
      // inner dimensions for open(), but resizeTo() takes the outer frame.
      async function fitProgramme(){
        await document.fonts.ready
        const frame=()=>new Promise(resolve=>requestAnimationFrame(resolve))
        await frame()
        const maxW=screen.availWidth-24,maxH=screen.availHeight-24
        if(maxW<320||maxH<240)return
        for(let pass=0;pass<3;pass++){
          const chromeW=Math.max(0,outerWidth-innerWidth)
          const chromeH=Math.max(0,outerHeight-innerHeight)
          const w=Math.min(maxW,680+chromeW)
          const h=Math.min(maxH,Math.ceil(panel.getBoundingClientRect().height)+28+chromeH)
          if(Math.abs(w-outerWidth)<3&&Math.abs(h-outerHeight)<3)break
          const before=[outerWidth,outerHeight]
          try{window.resizeTo(w,h)}catch{return}
          await frame();await frame()
          if(outerWidth===before[0]&&outerHeight===before[1])break
        }
        const x=screen.availLeft||0,y=screen.availTop||0
        const left=Math.max(x,Math.min(screenX,x+screen.availWidth-outerWidth))
        const top=Math.max(y,Math.min(screenY,y+screen.availHeight-outerHeight))
        if(left!==screenX||top!==screenY){
          try{window.moveTo(left,top)}catch{}
        }
      }
      window.addEventListener('pageshow',fitProgramme)
    }
  }

  const listing=find('#nowNext')
  const logoView=guide&&find('#mainTable')?'guide':listing?'now':find('#mapping .mapForm')?'mapping':
    path.endsWith('/ChannelDataRes')&&find('table.channelList')?'channels':find('#scheduleHeading')?'schedules':find('#homeHeading')?'home':find('#recordingsHeading')?'recordings':null
  let refreshLogos=()=>{}
  if(logoView && !login && !popup && find('meta[name=channel-logos]')){
    const key='tvsp-logos-'+logoView
    let enabled=false
    try{enabled=localStorage.getItem(key)==='1'}catch{}
    function setLogos(value){
      enabled=value
      try{localStorage.setItem(key,enabled?'1':'0')}catch{}
      refreshLogos()
    }
    const button=document.createElement('button')
    button.type='button'
    button.className='tool channelLogoButton'
    button.innerHTML='<svg width="23" height="23" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round" aria-hidden="true"><rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="8.5" cy="8.5" r="1.5"/><path d="m3 17 5-5 3 3 5-6 5 6"/></svg><span></span>'
    function sync(){
      button.setAttribute('aria-pressed',String(enabled))
      button.lastElementChild.textContent=enabled?'Hide Logos':'Show Logos'
    }
    button.onclick=()=>{setLogos(!enabled);sync()}
    sync()
    if(guide){
      const back=find('.pageBack')
      const bar=document.createElement('div')
      bar.className='guideLogoBar'
      back.before(bar)
      bar.append(back,button)
    }else{
      const tools=find('.pageHeading .flex')
      if(tools)tools.prepend(button)
      else find('.pageHeading')?.append(button)
    }
    const selector={
      guide:'#mainTable .epgTable:nth-child(2) th:not(:first-child)',
      now:'#nowNext .pair:not(.labels) > b',
      mapping:'main .dataList tbody tr > td:first-child:not([colspan])',
      home:'.scheduletable .scheduleChannel',
      schedules:'.scheduletable .scheduleChannel',
      channels:'table.channelList .channelName',
      recordings:'.recordingChannel'
    }[logoView]
    // Reuse loaded images when Now & Next replaces its rows every 30 seconds.
    const images=new Map()
    function draw(cell,name){
      if(!name)return
      let img=images.get(name)
      if(!img){
        img=new Image()
        img.alt=''
        img.className='channelBadge'
        if(listing)images.set(name,img)
        img.onerror=()=>{img.remove();images.delete(name)}
        img.src='/servlet/ChannelLogo?channel='+encodeURIComponent(name)
      }
      img.onload=()=>{
        if(enabled && cell.isConnected)cell.prepend(img)
      }
      if(img.complete && img.naturalWidth)img.onload()
    }
    refreshLogos=()=>{
      document.querySelectorAll('img.channelBadge').forEach(img=>img.remove())
      if(!enabled)return
      for(const cell of document.querySelectorAll(selector)){
        // Calvi emits each word of a channel name in its own dnline.
        const name=guide?Array.from(cell.querySelectorAll('dnline'),n=>n.textContent).join(' '):cell.textContent
        draw(cell,name.trim())
      }
    }
    refreshLogos()
  }
  if(listing){
    listing.onclick=e=>{
      const a=e.target.closest('a.programme')
      if(!a || e.ctrlKey || e.metaKey || e.shiftKey) return
      if(openProgramme(a.href)) e.preventDefault()
    }
    let busy=false
    async function update(){
      if(busy || document.hidden)return
      busy=true
      try {
        const response=await fetch(location.href,{cache:'no-store'})
        const doc=new DOMParser().parseFromString(await response.text(),'text/html')
        const fresh=doc.querySelector('#nowNext')
        if (!fresh) throw Error()
        const selected=listing.contains(document.activeElement) ? document.activeElement.href : null
        listing.replaceChildren(...fresh.childNodes)
        refreshLogos()
        if(selected) Array.from(listing.querySelectorAll('a')).find(a=>a.href===selected)?.focus({preventScroll:true})
        head.querySelector('.live small').textContent=doc.querySelector('meta[name=recorder]').content
      } catch {listing.querySelector('h2').textContent='Listings may be out of date. Refresh to reconnect.'}
      finally {busy=false}
    }
    setInterval(update,30000)
    document.addEventListener('visibilitychange',update)
  }
})()
