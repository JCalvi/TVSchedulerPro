// Shared by the Windows desktop pages. The remote-control themes own their layout.
(() => {
  const body = document.body
  const path = location.pathname
  const action = new URLSearchParams(location.search).get('action')
  const find = s => document.querySelector(s)
  const login = !find('meta[name=recorder]')
  const popup = window.opener && window.name === 'popup'
  const guide = path.endsWith('/EpgDataRes') && action === '12'
  const remote = location.protocol === 'https:'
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
    ['Search','search','/servlet/EpgDataRes?action=22'],
    ['Watch List','blue-watch','/servlet/EpgAutoAddDataRes?action=36']
  ]
  if (!remote) pages.push(['Recordings','blue-recordings','/servlet/FileManagementDataRes'],['Settings','settings','/settings.html'])
  const active = path === '/' ? 0 : /ScheduleDataRes|ArchiveDataRes/.test(path) ? 1 :
    path.endsWith('/EpgDataRes') && action === 'now' ? 2 :
    guide || path.endsWith('/EpgDataRes') && action === '06' ? 3 :
    path.endsWith('/EpgDataRes') && action === '22' ? 4 :
    path.endsWith('/EpgAutoAddDataRes') && ['36','33'].includes(action) ? 5 :
    path.endsWith('/FileManagementDataRes') ? 6 : 7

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
  if (settings) {
    const groups = document.createElement('main')
    groups.innerHTML='<h1>System Options and Settings</h1><div class="grid"></div>'
    const table = find('center table')
    for (const title of table.querySelectorAll('td > img + .areaTitle')) {
      const cell=title.parentElement
      const list=cell.parentElement.nextElementSibling?.cells[cell.cellIndex]
      if (!list) continue
      const section=document.createElement('section')
      section.innerHTML='<div class="band"><h2></h2></div>'
      const img=cell.querySelector('img')
      const icon={'Files & Paths':'files','EPG Options':'guide','EPG Data Source Options':'source'}[title.textContent.trim()]
      if(icon)img.src='/images/blue-'+icon+'.svg'
      section.querySelector('h2').append(img,title.textContent)
      for (const link of list.querySelectorAll('a')) {
        link.className='setting'
        link.textContent=link.textContent.trim()
        section.append(link)
      }
      groups.lastElementChild.append(section)
    }
    if (groups.lastElementChild.children.length) {
      body.classList.remove('legacy')
      find('center').replaceWith(groups)
    }
  }
  if (guide && find('#mainDiv')) {
    // The two vertical themes compute their height differently. Fit the
    // viewport after resizing the shared header without shifting timers.
    const pane=find('#mainDiv')
    function fit(){
      pane.style.height=Math.max(160,innerHeight-pane.getBoundingClientRect().top)+'px'
    }
    window.addEventListener('load',fit)
    window.addEventListener('resize',fit)
    new ResizeObserver(fit).observe(find('#mainTable'))
  }
  if (legacy && !settings) {
    const center=find('body > center')
    if (center) {
      const titles={'':'System Information','02':'General Options','06':'Auto Delete List','08':'Task List','41':'Email Notifications','45':'Settings Backup','19':'Theme Options','22':'Edit Task'}
      const autoTitles={'03':'Auto-Add Options','14':'Auto-Add Options','08':'Edit Match List','25':'Auto-Add Conflicts'}
      const name=path.endsWith('/SystemDataRes') ? titles[action||''] :
        path.endsWith('/EpgAutoAddDataRes') ? autoTitles[action] :
        path.endsWith('/FileManagementDataRes') ? 'Recorded Files' :
        path.endsWith('/EpgDataRes') && action==='16' ? 'EPG Data Source Options' :
        find('form[name=qsearch]') ? 'Quick Search the EPG' : ''
      if(name && !popup){
        const title=document.createElement('h1')
        title.className='legacyTitle'
        title.textContent=name
        center.before(title)
        for(const label of center.querySelectorAll('.areaTitle,strong,b')){
          if(label.textContent.trim()===name && !label.closest('a,form') && label.parentElement.childElementCount===1)label.remove()
        }
      }
      for(const td of center.querySelectorAll('td')) {
        if (td.style.border && td.querySelector(':scope > .areaTitle')) td.classList.add('groupLabel')
      }
      if (path.endsWith('/FileManagementDataRes')) {
        center.querySelectorAll(':scope > table').forEach(t=>t.classList.add('files'))
      }
    }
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
      const a=document.createElement('a')
      a.href=url
      const ext=image.startsWith('blue-')?'svg':'png'
      a.innerHTML=`<img alt="" src="/images/${image}.${ext}">`
      a.append(name)
      if(i===active){a.className='sel';a.setAttribute('aria-current','page')}
      nav.append(a)
    })
    nav.insertAdjacentHTML('beforeend',`<div class="tools">
      <button type="button" aria-pressed="false">Compact</button>
      <select aria-label="Colour scheme"><option value="">Daylight</option>
      <option value="blue">V299 Blue</option><option value="dark">Midnight</option></select></div>`)
    head.after(nav)
    if(path!=='/'){
      const old=Array.from(document.querySelectorAll('a[href]')).find(a=>
        a.querySelector('img[src="/images/back.png"]') && a.origin===location.origin && !a.querySelector('table,form'))
      let parent=active===7 && !settings ? '/settings.html' : '/'
      if(active===1 && path+location.search!==pages[1][2])parent=pages[1][2]
      if(active===5 && action==='33')parent=pages[5][2]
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
    img.src='/images/blue-'+match[1].toLowerCase()+'.svg'
    img.width=img.height=23
    img.classList.add('blueIcon')
  }
  window.showHelp=name=>{
    const width=Math.min(screen.availWidth-24,680), height=Math.min(screen.availHeight-90,560)
    window.open('/docs/popup/'+encodeURIComponent(name)+'.html','help_popup',
      `width=${width},height=${height},scrollbars=yes,resizable=yes`)?.focus()
  }
  const density=nav.querySelector('button'), scheme=nav.querySelector('select')
  function preferences(){
    let colour='',compact=false
    try {
      colour=localStorage.getItem('tvsp-colour') || ''
      compact=localStorage.getItem('tvsp-compact')==='1'
    } catch {}
    body.classList.toggle('dark',colour==='dark')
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

  const listing=find('#nowNext')
  if(listing){
    listing.onclick=e=>{
      const a=e.target.closest('a.programme')
      if(!a || e.ctrlKey || e.metaKey || e.shiftKey) return
      if(window.open(a.href,'popup','width=560,height=540,scrollbars=yes,resizable=yes')) e.preventDefault()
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
        if(selected) Array.from(listing.querySelectorAll('a')).find(a=>a.href===selected)?.focus({preventScroll:true})
        head.querySelector('.live small').textContent=doc.querySelector('meta[name=recorder]').content
      } catch {listing.querySelector('h2').textContent='Listings may be out of date. Refresh to reconnect.'}
      finally {busy=false}
    }
    setInterval(update,30000)
    document.addEventListener('visibilitychange',update)
  }
})()
