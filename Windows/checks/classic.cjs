// Published Windows service on an ephemeral GitHub runner, using a disposable schedule.
const { chromium } = require('playwright-core')
const { spawn, spawnSync } = require('node:child_process')
const fs = require('node:fs')
const path = require('node:path')
const assert = require('node:assert/strict')
const { setTimeout: wait } = require('node:timers/promises')
const base = 'http://localhost:8420'
const data = path.join(process.env.ProgramData, 'TV Scheduler Pro Windows')
const out = path.resolve('classic-previews')
const stamp = ms => new Date(ms).toISOString().slice(0,19).replace(/[-T:]/g,'')+' +0000'
async function verify(){
  assert.equal(process.env.GITHUB_ACTIONS,'true')
  // Native helper tests run first and can now create the Windows Logs directory.
  if(fs.existsSync(data)){
    assert.deepEqual(fs.readdirSync(data),['Logs'],'Refusing to overwrite existing data')
    const logs=path.join(data,'Logs')
    assert.ok(fs.lstatSync(data).isDirectory() && fs.lstatSync(logs).isDirectory())
    for(const file of fs.readdirSync(logs,{withFileTypes:true}))
      assert.ok(file.isFile() && file.name.endsWith('.log'),'Unexpected native log entry')
    console.log('Native helper logs isolated under Windows data root')
  }
  fs.mkdirSync(out,{recursive:true})
  let service = spawn(path.resolve('Windows/dist/TVSchedulerPro.exe'),[],{stdio:'inherit'})
  let browser
  try {
    for(let i=0;i<60;i++){
      if(service.exitCode!==null) throw Error('Service failed to start')
      if(await fetch(base).then(r=>r.ok).catch(()=>false))break
      await wait(500)
    }
    for(const origin of ['http://127.0.0.1:8420','http://[::1]:8420',base])
      assert.equal((await fetch(origin)).status,200,origin)
    const rejected=await new Promise((resolve,reject)=>require('node:http').get(base,{headers:{Host:'invalid.example:8420'}},res=>{
      res.resume()
      resolve(res.statusCode)
    }).on('error',reject))
    assert.equal(rejected,403)
    const key = fs.readFileSync(path.join(data,'access.txt'),'utf8').trim()
    const seed = async (route,body)=>{
      const r=await fetch(base+'/'+route,{method:'POST',headers:{'X-TVSP':key,...(route==='rules'?{'Content-Type':'application/json'}:{})},body})
      assert.equal(r.status,200,await r.text())
    }
    const channels=['ABC TV','Seven','Nine','10','SBS']
    const shows=['News','The afternoon show','Local stories','Wild coast','In the kitchen']
    await seed('channels','<channels>'+channels.map((name,i)=>'<channel name="'+name+'"><frequency>226500</frequency><bandwidth>7</bandwidth><program_id>'+(i+1)+'</program_id><video_id>512</video_id><audio_id type="1">650</audio_id><capture_type>2</capture_type></channel>').join('')+'</channels>')
    const now=Date.now()
    const start=Math.floor(now/1800000)*1800000
    await seed('guide','<tv>'+channels.map((name,i)=>'<channel id="'+i+'"><display-name>'+name+'</display-name></channel>').join('')+
      channels.flatMap((name,i)=>Array.from({length:48},(_,n)=>{
        const t=start+(n-8)*1800000
        return '<programme channel="'+i+'" start="'+stamp(t)+'" stop="'+stamp(t+1800000)+'"><title>'+shows[(i+n)%shows.length]+'</title><category>News</category></programme>'
      })).join('')+'</tv>')
    const readJson=async route=>{
      const response=await fetch(base+'/'+route,{headers:{'X-TVSP':key}})
      assert.equal(response.status,200)
      return response.json()
    }
    const snapshot=await readJson('state')
    assert.equal(snapshot.channels['ABC TV'].programId,1)
    assert.deepEqual(snapshot.jobs,[])
    const listing=await readJson('guide?q=News')
    assert.ok(listing.shows.length>0 && listing.shows.every(s=>s.title==='News'))
    console.log('Published state and guide JSON contracts passed')
    // Exercise the PVR HTTP routes on the actual published Native AOT backend.
    assert.equal((await fetch(base+'/api/pvr/v1/channels')).status,401)
    assert.equal((await fetch(base+'/api/pvr/v1/channels',{headers:{'X-TVSP':'invalid'}})).status,401)
    const pvrChannels=await readJson('api/pvr/v1/channels')
    assert.equal(pvrChannels.length,channels.length)
    const abc=pvrChannels.find(c=>c.name==='ABC TV')
    assert.ok(abc && Number.isInteger(abc.id) && abc.id>0)
    const pvrStart=Math.floor(now/1000),pvrEnd=pvrStart+7200
    const pvrGuide=await readJson('api/pvr/v1/epg/'+abc.id+'?start='+pvrStart+'&end='+pvrEnd)
    assert.ok(pvrGuide.length>0 && pvrGuide.every(p=>p.channelId===abc.id && p.start<pvrEnd && p.end>pvrStart))
    assert.deepEqual(await readJson('api/pvr/v1/timers'),[])
    assert.deepEqual(await readJson('api/pvr/v1/recordings'),[])
    assert.equal((await fetch(base+'/api/pvr/v1/recordings/00000000-0000-0000-0000-000000000000/stream',{headers:{'X-TVSP':key}})).status,404)
    assert.equal((await fetch(base+'/api/pvr/v1/recordings/events')).status,401)
    console.log('Published authenticated PVR channels, EPG, timers and recordings routes passed')
    // Exercise a persistent web subscription against Kodi's timer operations.
    const syncAbort=new AbortController()
    const syncTimeout=setTimeout(()=>syncAbort.abort(),15000)
    try {
      const headers={'X-TVSP':key,'Content-Type':'application/json'}
      const url=base+'/api/pvr/v1/timers'
      const web=await fetch(base+'/servlet/ScheduleDataRes?action=watch&version=initial',{headers,signal:syncAbort.signal})
      assert.equal(web.status,200)
      assert.match(web.headers.get('content-type'),/text\/event-stream/)
      const reader=web.body.getReader(),decoder=new TextDecoder()
      let pending=''
      const event=async()=>{
        while(!pending.includes('\n\n')){
          const {value,done}=await reader.read()
          assert.equal(done,false)
          pending+=decoder.decode(value,{stream:true})
        }
        const n=pending.indexOf('\n\n'), message=pending.slice(0,n)
        pending=pending.slice(n+2)
        assert.match(message,/^data: [a-f0-9]+:\d+$/)
        return message
      }
      let old=await event()
      const timer={channelId:abc.id,title:'TVSP sync test',start:pvrStart+3600,end:pvrStart+5400,before:0,after:0}
      assert.equal((await fetch(url,{method:'POST',headers,body:JSON.stringify(timer)})).status,204)
      let changed=await event();assert.notEqual(changed,old)
      const id=(await readJson('api/pvr/v1/timers')).find(x=>x.title===timer.title).id
      const updated={...timer,end:timer.end+300}
      assert.equal((await fetch(url+'/'+id,{method:'PUT',headers,body:JSON.stringify(updated)})).status,204)
      old=changed;changed=await event();assert.notEqual(changed,old)
      assert.equal((await readJson('api/pvr/v1/timers')).find(x=>x.id===id).end,updated.end)
      assert.equal((await fetch(url+'/'+id,{method:'DELETE',headers})).status,204)
      old=changed;changed=await event();assert.notEqual(changed,old)
      assert.deepEqual(await readJson('api/pvr/v1/timers'),[])
      const job=(await readJson('state')).jobs.find(x=>x.show.title===timer.title)
      const removed=await fetch(base+'/servlet/ScheduleDataRes?action=04&id='+job.id,{method:'POST',headers,redirect:'manual'})
      assert.equal(removed.status,302)
      assert.equal((await fetch(url+'/'+id,{method:'DELETE',headers})).status,204)
      assert.deepEqual((await readJson('state')).jobs,[])
      console.log('Kodi add/edit/delete pushed to the TVSP web event stream; repeated deletion passed')
    }finally{clearTimeout(syncTimeout);syncAbort.abort()}
    browser=await chromium.launch({channel:'msedge',headless:true})
    const hmac=(secret,value)=>require('node:crypto').createHmac('sha256',secret).update(value).digest()
    for(const dest of ['kb','main']){
      const challenge=await fetch(base+'/launch/challenge',{method:'POST',headers:{'X-TVSP-Launch':'1'}})
      assert.equal(challenge.status,200)
      const id=await challenge.text()
      assert.match(id,/^[0-9A-F]{64}$/)
      const signature=hmac(hmac(key,'TVSP local quick launch v1'),'localhost:8420/'+id).toString('hex').toUpperCase()
      const proof=id+'.'+signature
      const redeem=(token,origin)=>fetch(base+'/launch/redeem',{method:'POST',headers:{'X-TVSP-Ticket':token,Origin:origin}})
      assert.equal((await redeem(proof,'http://untrusted.invalid')).status,403)
      assert.equal((await redeem(id+'.'+'0'.repeat(64),base)).status,403)
      const launch=await browser.newPage()
      await launch.goto(base+'/launch#'+dest+'/'+proof,{waitUntil:'commit'})
      await launch.waitForURL(base+(dest==='kb'?'/servlet/ApplyTransformRes?xml=null&xsl=kb-root':'/'),{timeout:12000})
      assert.equal(await launch.locator('#login').count(),0)
      assert.ok((await launch.context().cookies()).some(c=>c.name==='tvsp-session'&&c.httpOnly&&c.sameSite==='Strict'))
      assert.equal((await redeem(proof,base)).status,403)
      await launch.close()
    }
    console.log('Local quick launch passed for KB and main including replay and origin rejection')
    const page=await browser.newPage({viewport:{width:1440,height:900}})
    page.setDefaultTimeout(10000)
    const errors=[]
    page.on('pageerror',e=>{console.error('Page error',page.url(),e.stack);errors.push(e.message)})
    page.on('response',r=>{if(r.status()>=400) errors.push(r.status()+' '+r.url())})
    async function capture(name){
      await page.waitForLoadState('load')
      await page.screenshot({path:path.join(out,name+'.png')})
    }
    await page.goto(base)
    await page.locator('#key').fill(key)
    await page.locator('#login input[type=submit]').click()
    await page.locator('nav a[href*="action=12"]').waitFor()
    assert.equal(await page.evaluate(()=>performance.getEntriesByType('navigation')[0].type),'navigate')
    assert.equal(await page.locator('nav>a').count(),7)
    // Check the packaged skins independently so new aliases do not ship extra copies.
    for(const theme of ['classic','modern']){
      const dir=path.resolve('Windows/dist/Classic/images',theme)
      const seen=new Map()
      for(const file of fs.readdirSync(dir).filter(f=>/\.(svg|png)$/i.test(f))){
        assert.ok(file.endsWith('.svg'),'Expected SVG artwork in '+theme+'/'+file)
        const bytes=fs.readFileSync(path.join(dir,file))
        if(theme==='modern'){
          const paints=[...bytes.toString().matchAll(/\b(?:stroke|fill)=["']([^"']+)["']/g)]
            .map(match=>match[1]).filter(value=>value!=='none')
          assert.ok(paints.length && paints.every(value=>value==='#223349'),'Unexpected Modern icon colour in '+file)
        }
        const data=bytes.toString('base64')
        assert.ok(!seen.has(data),theme+' duplicates: '+file+' and '+seen.get(data))
        seen.set(data,file)
      }
    }
    assert.deepEqual(fs.readdirSync('Windows/dist/Classic',{recursive:true}).filter(f=>/\.png$/i.test(f)),[])
    // Shared templates retain the flat PNG URLs. All three routes must serve the same icon.
    const pngNames=["add","addsch","auto-delete","back","backup","capture","delete","cardsetup","stop","disk","down01","edit","email","auto_add","exclaim","export","+5","files","general","epg","help","home","import","info","log","multipath","next-schedule","now_next","pattern","play","recording-live","ManageFiles","reload","schedule","search","settings","showchildren","skip","source","stopitem","system-info","RunTask","tick","up01","watch"]
    assert.equal(pngNames.length,45)
    const classicNames=[...pngNames,'logo']
    for(const name of classicNames){
      const stem=encodeURIComponent(name)
      const bytes=fs.readFileSync(path.resolve('Windows/dist/Classic/images/classic',name+'.svg'))
      assert.doesNotMatch(bytes.toString(),/<image\b|data:image|\bNaN\b/i,name)
      for(const url of ['classic/'+stem+'.svg',stem+'.png','classic/'+stem+'.png']){
        const response=await page.request.get(base+'/images/'+url)
        assert.equal(response.status(),200,url)
        assert.equal(response.headers()['content-type'],'image/svg+xml',url)
        assert.ok(bytes.equals(await response.body()),url)
      }
    }
    await page.evaluate(names=>Promise.all(names.map(async name=>{
      const icon=new Image()
      icon.src='/images/classic/'+encodeURIComponent(name)+'.svg'
      await icon.decode()
    })),classicNames)
    for(const [oldName,newName] of [['scan.svg','modern/scan.svg'],['classic-scan.svg','classic/scan.svg'],['classic-logos.svg','classic/logos.svg']]){
      const oldIcon=await page.request.get(base+'/images/'+oldName)
      const newIcon=await page.request.get(base+'/images/'+newName)
      assert.equal(oldIcon.status(),200,oldName)
      assert.equal(newIcon.status(),200,newName)
      assert.ok((await oldIcon.body()).equals(await newIcon.body()),oldName)
    }
    assert.equal(await page.locator('nav a img').count(),7)
    assert.equal(await page.locator('nav a img[src="/images/watch.png"]').count(),0)
    assert.equal(await page.locator('nav a img[src="/images/ManageFiles.png"]').count(),1)

    assert.equal(await page.locator('#homeHeading .channelLogoButton').count(),0,'No Home toggle without a logo folder')
    assert.equal(await page.locator('#nowNext').count(),0)
    assert.equal(await page.inputValue('nav select'),'modern','Fresh browser defaults to Modern Light')
    await page.selectOption('nav select','blue')
    await page.click('nav button')
    await page.click('nav a[href*="action=now"]')
    await page.locator('#nowNext progress').first().waitFor()
    assert.equal(await page.locator('#nowNext .pair:not(.labels)').count(),5)
    assert.equal(await page.locator('#nowNext a.programme').count(),10)
    assert.ok(await page.locator('body.blue.compact').count())
    assert.equal(await page.locator('body').evaluate(el=>getComputedStyle(el).backgroundColor),'rgb(113, 148, 246)')
    await capture('NowNext')
    await page.selectOption('nav select','dark')
    await page.reload()
    assert.ok(await page.locator('body.dark.compact').count())
    const [details]=await Promise.all([page.waitForEvent('popup'),page.locator('#nowNext a').first().click()])
    await details.locator('a[href*="action=add&"]').waitFor()
    await details.locator('body.programmeDetails > table').waitFor()
    assert.equal(await details.title(),'Programme details')
    await details.setViewportSize({width:680,height:580})
    assert.ok(await details.evaluate(()=>document.scrollingElement.scrollHeight<=innerHeight))
    await details.setViewportSize({width:500,height:450})
    await details.evaluate(()=>{
      const cell=document.querySelector('body > table tr:last-child td')
      cell.textContent='An extended programme description. '.repeat(120)
    })
    assert.ok(await details.evaluate(()=>document.scrollingElement.scrollWidth<=innerWidth&&document.scrollingElement.scrollHeight>innerHeight))
    await details.close()
    await page.selectOption('nav select','')
    await page.click('nav button')
    console.log('Now & Next, programme details, compact layout and remembered colour schemes passed')
    assert.ok(await page.locator('img[src="/images/logo.png"]').evaluate(el=>el.naturalWidth>0))
    await page.getByText('Schedules',{exact:true}).click()
    await page.getByText('Add New',{exact:true}).click()
    await page.locator('td.calendarToday a').click()
    await page.locator('input[name=channel]').first().check()
    await page.fill('#name','Evening programme')
    await page.fill('#duration','60')
    await page.locator('input[name=Submit2]').click()
    await page.getByText('Evening programme',{exact:true}).waitFor()
    assert.equal(await page.locator('a.tool.primary[href="/servlet/ArchiveDataRes?action=showArchive"]').textContent(),'View Archive')
    const retention=page.locator('.archiveRetention')
    assert.ok(await retention.evaluate(panel=>{
      const help=panel.querySelector(':scope > button.helpIcon').getBoundingClientRect()
      const title=panel.querySelector('summary').getBoundingClientRect()
      return help.width>0 && help.top>=title.top && help.bottom<=title.bottom && title.right-help.right<=20
    }))
    assert.equal(await retention.locator('form').last().locator('a.archiveEnd').count(),1)
    const historyHelp=await page.request.get(base+'/docs/popup/sch.autodel.html')
    assert.match(await historyHelp.text(),/<b>Schedule Autodelete<\/b>/)
    await capture('Schedules')
    // Bounded weekly scheduling in the replacement Classic form.
    await page.getByText('Add New',{exact:true}).click()
    await page.locator('td.calendarToday a').click()
    await page.locator('input[name=channel]').last().check()
    await page.fill('#name','Fixed weekly test')
    await page.fill('#duration','30')
    await page.locator('input[name=type][value="2"]').check()
    await page.fill('input[name=occurrences]','3')
    assert.equal(await page.getByRole('button',{name:'Record now'}).count(),1)
    assert.ok(await page.locator('.scheduleActions').evaluate(row=>{
      const [submit,now]=Array.from(row.children,b=>b.getBoundingClientRect())
      return submit.width===now.width && submit.height===now.height && now.right===row.getBoundingClientRect().right
    }))
    await Promise.all([page.waitForNavigation(),page.locator('input[name=Submit2]').click()])
    const fixed=(await readJson('state')).jobs.filter(j=>j.show.title==='Fixed weekly test')
    assert.equal(fixed.length,3)
    assert.ok(fixed.every(j=>j.repeat===0))
    await page.goto(base)
    for(const job of fixed){
      const r=await fetch(base+'/servlet/ScheduleDataRes?action=04&id='+job.id,{method:'POST',headers:{'X-TVSP':key},redirect:'manual'})
      assert.equal(r.status,302)
    }
    assert.equal((await page.request.get(base+'/windows',{maxRedirects:0})).status(),302)
    console.log('Classic bounded schedules and legacy bookmark redirect passed')
    await page.goto(base)
    assert.ok(await page.getByText('TV Scheduler Pro 1.0.'+process.env.GITHUB_RUN_NUMBER+' · Windows x64',{exact:true}).isVisible(),'Home version must match CI build')
    // Read final theme colours after CSS transitions triggered by restored preferences.
    const background=selector=>page.locator(selector).first().evaluate(async e=>{
      await new Promise(resolve=>requestAnimationFrame(resolve))
      getComputedStyle(e).backgroundColor
      await Promise.allSettled(e.getAnimations().filter(a=>a instanceof CSSTransition).map(a=>a.finished))
      return getComputedStyle(e).backgroundColor
    })
    assert.equal(await background('nav'),'rgb(255, 255, 255)')
    assert.equal(await background('.pageHeading'),'rgb(213, 230, 248)')
    assert.equal(await background('main section'),'rgb(255, 255, 255)')
    await capture('Home')
    assert.deepEqual(await page.locator('nav select option').allTextContents(),['Classic Light','Classic Blue','Classic Dark','Modern Light','Modern Blue','Modern Dark']
    )
    for(const [id,colour] of [['modern-blue','rgb(25, 56, 87)'],['modern-dark','rgb(32, 36, 43)']]){
      await page.selectOption('nav select',id)
      await page.reload()
      assert.equal(await page.inputValue('nav select'),id)
      assert.ok(await page.locator('body.modern.dark').count())
      assert.equal(await background('nav'),colour)
      assert.equal(await background('main section'),colour)
      await capture(id)
    }
    assert.equal(await page.locator('nav optgroup').count(),2)
    await page.selectOption('nav select','modern')
    await page.reload()
    assert.equal(await page.inputValue('nav select'),'modern')
    assert.ok(await page.locator('body.modern').count())
    assert.equal(await background('main .band'),'rgb(249, 251, 253)')
    assert.equal(await background('.pageHeading'),'rgb(232, 235, 241)')
    assert.equal(await page.locator('.pageHeading').first().evaluate(e=>getComputedStyle(e).backgroundImage),
      'linear-gradient(105deg, rgb(237, 240, 246), rgb(228, 231, 237))')
    assert.ok(await page.locator('nav a img').evaluateAll(images=>images.length===7 &&
      images.every(i=>getComputedStyle(i).content.includes('/images/modern/'))))
    // All 45 actions still resolve, including the ones sharing Modern artwork.
    await page.evaluate(async names=>{
      const shared={
        'next-schedule':'schedule',addsch:'schedule','recording-live':'now_next',
        capture:'disk',multipath:'disk',RunTask:'settings','auto-delete':'delete',
        pattern:'log',stopitem:'stop',auto_add:'add','system-info':'info',source:'files',backup:'export'
      }
      const fixtures=document.createElement('div')
      fixtures.hidden=true
      document.body.append(fixtures)
      try{
        await Promise.all(names.map(async name=>{
          const original=new Image()
          original.src='/images/'+name+'.png'
          fixtures.append(original)
          const url='/images/modern/'+(shared[name]??name)+'.svg'
          if(!getComputedStyle(original).content.endsWith(url+'")'))throw Error('Wrong icon for '+name)
          const replacement=new Image()
          replacement.src=url
          await replacement.decode()
        }))
      }finally{fixtures.remove()}
    },pngNames)
    assert.ok(await page.locator('.wakeTimer b').evaluate(b=>
      getComputedStyle(b,'::before').backgroundImage.includes('/images/modern/clock.svg')))
    assert.ok(await page.locator('.brand img').evaluate(i=>getComputedStyle(i).content.includes('/images/tvsp.svg')))
    await page.evaluate(async()=>{
      const mark=new Image()
      mark.src='/images/tvsp.svg'
      await mark.decode()
      if(!mark.naturalWidth || !mark.naturalHeight)throw Error('Missing TVSP brand artwork')
    })
    for(const bar of await page.locator('.diskSpace progress').all()){
      assert.ok(await bar.isVisible())
      assert.ok(await bar.evaluate(e=>e.max>0 && e.position>=0 && e.position<=1))
    }
    await capture('ModernHome')
    await page.click('nav a[href="/settings.html"]')
    await page.locator('body.modern .setting').first().waitFor({state:'visible',timeout:8000})
    assert.ok(await page.locator('body.modern .setting').count())
    await capture('ModernSettings')
    await page.goto(base+'/servlet/EpgDataRes?action=16')
    await page.click('#safeAdvanced > summary')
    const helpButtons=page.locator('#safeSetup button.guideHelp')
    assert.equal(await helpButtons.count(),9)
    for(const button of await helpButtons.all()){
      assert.ok(await button.evaluate(el=>{
        const rect=el.getBoundingClientRect(),parent=el.parentElement.getBoundingClientRect()
        const icon=el.querySelector('img')
        return el.parentElement.matches('.band,summary') && icon.getAttribute('src')==='/images/help.png' &&
          icon.width===24 && icon.height===24 && rect.top>=parent.top && rect.bottom<=parent.bottom &&
          rect.left>=parent.left && rect.right<=parent.right
      }),await button.getAttribute('aria-label'))
    }
    await page.click('[popovertarget="help-sources"].guideHelp')
    assert.match(await page.innerText('#help-sources'),/How merge methods work/)
    await page.keyboard.press('Escape')
    await page.click('#safeAdvanced > summary .guideHelp')
    assert.ok(await page.isVisible('#help-advanced'))
    await page.keyboard.press('Escape')
    assert.ok(await page.isVisible('#safeAdvanced .advancedOptions'))
    await page.evaluate(()=>window.scrollTo(0,0))
    await page.screenshot({path:path.join(out,'ModernGuideHelp.png'),fullPage:true})
    await page.selectOption('nav select','')
    await page.goto(base)
    assert.equal(await page.inputValue('nav select'),'')
    assert.equal(await background('.pageHeading'),'rgb(213, 230, 248)')
    assert.equal(await page.locator('.diskSpace progress:visible').count(),0)
    console.log('Modern theme, outline icons, persistent preferences and return to Classic Light passed')
    await page.locator('nav a[href*="action=12"]').click()
    await page.locator('.epgProgram').first().waitFor({state:'attached'})
    await capture('Guide')
    await page.goto(base+'/settings.html')
    assert.equal(await page.locator('main .grid section').count(),6)
    assert.deepEqual(await page.locator('main .grid section h2').allTextContents(),
      ['Devices and Channels','Tasks','EPG Lists','EPG Data Sources','Files & Paths','System & Preferences'])
    const cards=page.locator('main .grid section')
    assert.deepEqual((await cards.nth(4).locator('.setting').allTextContents()).slice(-2),['Remote Playback','Network Access'])
    assert.deepEqual(await cards.last().locator('.setting').allTextContents(),
      ['General Options','Email Notifications','Theme & Appearance','Settings Backup','System Info'])
    assert.deepEqual(await cards.last().locator('a.setting').evaluateAll(links=>links.map(a=>new URL(a.href).searchParams.get('action'))),
      ['02','41','19','45',null])
    for(const [icon,name] of [[cards.last().locator('h2 img'),'modern/processor.svg'],
      [cards.last().locator('.setting').nth(0).locator('img'),'general.png'],
      [cards.last().locator('.setting').nth(2).locator('img'),'modern/palette.svg'],
      [cards.nth(4).locator('.setting[href*="action=playback"] img'),'modern/cast.svg']]){
      assert.equal(await icon.getAttribute('src'),'/images/'+name)
      await icon.evaluate(i=>i.decode())
    }
    // Check the resolved theme artwork, including CSS replacements.
    const settingsImages=page.locator('nav a img, main .grid img')
    const artwork=await settingsImages.evaluateAll(async images=>Promise.all(images.map(async image=>{
      await image.decode()
      const content=getComputedStyle(image).content
      return content.startsWith('url(')?content:image.src
    })))
    assert.equal(new Set(artwork).size,artwork.length,'Settings icons must be distinct, including navigation')
    const settingStyle=await page.inputValue('nav select')
    for(const id of ['','blue','dark','modern','modern-blue','modern-dark']){
      await page.selectOption('nav select',id)
      const icons=await page.locator('main .grid img[src$=".svg"]').evaluateAll(async images=>Promise.all(images.map(async i=>{
        const style=getComputedStyle(i)
        if(document.body.classList.contains('modern')){
          const dark=document.body.classList.contains('dark')
          if(dark ? !style.filter.includes('invert(1)') : style.filter!=='none')
            throw Error('Unexpected Modern Settings filter for '+i.src+': '+style.filter)
        }
        const css=style.content
        const replacement=new Image()
        replacement.src=css.startsWith('url(')?css.slice(5,-2):i.src
        await replacement.decode()
        const stem=url=>new URL(url).pathname.split('/').pop().split('.')[0]
        const classic={checklist:'RunTask',database:'source','calendar-add':'addsch',filmstrip:'recording-live'}
        const name=stem(i.src)
        const expected=document.body.classList.contains('modern')?name:(classic[name]??name)
        if(expected!==stem(replacement.src))throw Error('Mismatched theme icon for '+i.src)
        return replacement.src
      })))
      assert.equal(icons.length,13)
      assert.equal(new Set(icons).size,icons.length)
      for(const src of icons)assert.ok(new URL(src).pathname.startsWith(id.startsWith('modern')?'/images/modern/':'/images/classic/'),src)
    }
    await page.selectOption('nav select',settingStyle)
    await capture('System')
    // SafeXMLTV is deliberately isolated from live listings and the recorder state.
    {
      const safeUrl=base+'/servlet/EpgDataRes?action=16'
      const profile=path.join(data,'safexmltv.xml')
      const guidePath=path.join(data,'guide.xml')
      const before=fs.existsSync(guidePath)?fs.readFileSync(guidePath):null
      const file=(name,content)=>({name,mimeType:'application/octet-stream',buffer:Buffer.from(content,'latin1')})
      const preview=async xml=>{
        await page.locator('#importOptions > summary').click()
        await page.setInputFiles('input[name=file]',file('config.xml',xml))
        await Promise.all([page.waitForNavigation(),page.click('button:has-text("Preview import")')])
      }
      assert.equal(await page.locator('a[href="/servlet/SafeXMLTV"]').count(),0)
      const sourcesLink=page.locator('a.setting[href="/servlet/EpgDataRes?action=16"]')
      assert.equal(await sourcesLink.count(),1)
      assert.equal((await sourcesLink.innerText()).trim(),'EPG Sources')
      await sourcesLink.click()
      assert.equal(await page.url(),safeUrl)
      await page.goto(base+'/servlet/SafeXMLTV')
      assert.equal(page.url(),safeUrl)
      const feeds=['abc','c31','nine','sbs','seven','ten'].map(x=>'epgscan\\'+x+'::600::1::+All::SubTitle::Full::+0000::NC')
      feeds.push('xmltv.net::180::1::+All::SubTitle::Full::+0000::NC')
      const xml='<?xml version="1.0" encoding="ISO-8859-1"?><safexmltv_config><location>melbourne</location><sources>'+feeds.join(';;\n')+'</sources><prereplace><![CDATA[<title>Café::<title>Test]]></prereplace><maxdays>7</maxdays><tzoffset>-0130</tzoffset><repeatpruneml>True</repeatpruneml><dcredits>False</dcredits><logdays>18</logdays><xmlroll>21</xmlroll><seconds>0</seconds><captures>legacy-folder</captures><charset>ISO-8859-1</charset><repeattag><![CDATA[<previously-shown/>]]></repeattag></safexmltv_config>'
      const sourceLabels=()=>page.locator('#safeRows .sourceLabel').allTextContents()
      assert.deepEqual(await sourceLabels(),['EPG from Broadcast','XMLTV.net'])
      await preview(xml.replace('<maxdays>', '<clipstart>True</clipstart><maxdays>'))
      assert.equal(await page.inputValue('[name=cfg_mindays]'),'0')
      assert.equal(await page.locator('[name=cfg_clipstart]').count(),0)
      await page.fill('[name=cfg_mindays]','1')
      assert.deepEqual(await sourceLabels(),['EPG from Broadcast','XMLTV.net'])
      assert.equal(await page.locator('#safeRows tr').count(),2,(await page.innerText('body')).slice(0,320))
      assert.equal(await page.inputValue('[name=cfg_prereplace]'),'<title>Café::<title>Test')
      assert.equal(fs.existsSync(profile),false)
      await capture('SafeXMLTV')
      assert.equal(await page.getByText('Legacy options and paths').count(),0)
      assert.equal(await page.locator('[name=cfg_captures]:visible,[name=cfg_logdays]:visible,[name=cfg_charset]:visible').count(),0)
      assert.equal(await page.isChecked('[name=cfg_repeatpruneml]'),true)
      assert.equal(await page.isChecked('[name=cfg_dcredits]'),false)
      await page.uncheck('[name=cfg_repeatpruneml]')
      await page.check('[name=cfg_dcredits]')
      await page.click('#safeAdvanced > summary')
      await page.locator('#safeAdvanced').evaluate(el=>el.scrollIntoView({block:'start'}))
      await capture('GuideAdvanced')
      assert.equal(await page.inputValue('[name=cfg_tzoffset]'),'-90')
      await page.fill('[name=cfg_tzoffset]','45')
      await page.locator('#safeProcessing').evaluate(el=>el.scrollIntoView({block:'start'}))
      await capture('SafeXMLTVProcessing')
      await page.click('[popovertarget="help-processing"].guideHelp')
      assert.match(await page.innerText('#help-processing'),/Minimum programmes/)
      await capture('GuideProcessingHelp')
      await page.click('#help-processing button')
      await page.click('#safeAdd')
      assert.equal(await page.locator('#safeRows tr').count(),3)
      await page.fill('[name=s2_0]','Extra feed')
      assert.equal((await sourceLabels())[2],'Extra feed')
      await page.selectOption('[name=kind2]','file')
      assert.ok(await page.isVisible('[name=filePath2]'))
      await page.locator('[data-do=remove]').last().click()
      await page.click('#addDestination')
      await page.click('#addDestination')
      assert.equal(await page.locator('#outputRows tr').count(),2)
      await page.locator('#outputRows [data-delete]').last().click()
      await page.fill('[name=output0]',path.join(process.env.RUNNER_TEMP,'safe-output-ci.xml'))
      await page.locator('#safeDestinations').evaluate(el=>el.scrollIntoView({block:'center'}))
      await capture('SafeXMLTVDestinations')
      await page.locator('[data-do=up]').last().click()
      assert.equal(await page.locator('[aria-label=Mode]').count(),0)
      assert.equal(await page.locator('#safeRows tr').last().locator('input:visible, [name=map0]:enabled').count(),0)
      await page.selectOption('[name=s0_4]','Description')
      await page.selectOption('[name=s1_4]','Empty')
      assert.equal(await page.locator('#safeRows input[type=file]:enabled').count(),1)
      await page.setInputFiles('input[name=map1]',file('channelmap.xml','<channelmap><ABC><name>ABC</name><source>123</source><offset>+0000</offset></ABC></channelmap>'))
      const folder=path.join(data,'history-fixture')
      fs.mkdirSync(path.join(folder,'nested'),{recursive:true})
      const captureRecord='<capture><epg_title>Test programme 0</epg_title><epg_subtitle>Episode 2</epg_subtitle></capture>'
      fs.writeFileSync(path.join(folder,'capture.XML'),captureRecord)
      fs.writeFileSync(path.join(folder,'nested','duplicate.xml'),captureRecord)
      fs.writeFileSync(path.join(folder,'unrelated.xml'),'<tv/>')
      fs.writeFileSync(path.join(folder,'ignore.ts'),'ignored')
      await page.locator('details:has(#recordingFolder) > summary').click()
      const folderDialog=page.waitForEvent('filechooser')
      await page.click('#chooseRecordingFolder')
      await (await folderDialog).setFiles(folder)
      await page.waitForFunction(()=>document.querySelector('#folderStatus').textContent.includes('3 XML files · 1 unique episode keys · 1 skipped'))
      await page.locator('#chooseRecordingFolder').evaluate(el=>el.scrollIntoView({block:'center'}))
      await capture('RepeatFolder')
      await page.setInputFiles('input[name=captureXml]',[
        file('capture.xml','<capture><epg_title>Title</epg_title><epg_subtitle>Episode 1</epg_subtitle></capture>'),
        file('joined.xml','<capture><epg_title>Series</epg_title><epg_subtitle>One / Two</epg_subtitle></capture>')])
      await page.setInputFiles('input[name=history]',file('repeatlist.txt','title#episode1\ntitle#episode1\ntitle#episode2'))
      await Promise.all([page.waitForNavigation(),page.click('#safeEdit input[type=submit]')])
      assert.ok(fs.existsSync(profile),(await page.innerText('body')).slice(0,320))
      assert.ok(!fs.readFileSync(profile,'utf8').includes('legacy-folder'))
      await page.goto(safeUrl)
      assert.deepEqual(await sourceLabels(),['XMLTV.net','EPG from Broadcast'])
      assert.equal(await page.inputValue('[name=output0]'),path.join(process.env.RUNNER_TEMP,'safe-output-ci.xml'))
      assert.equal(await page.locator('#safeRows [name=row]').count(),2)
      assert.equal(await page.inputValue('[name=s1_2]'),'1')
      assert.equal(await page.inputValue('[name=s0_0]'),'xmltv.net')
      assert.equal(await page.inputValue('[name=s0_4]'),'Empty')
      assert.equal(await page.inputValue('[name=s1_4]'),'Description')
      assert.equal(await page.inputValue('[name=cfg_prereplace]'),'<title>Café::<title>Test')
      assert.match(await page.innerText('body'),/6 saved entries/)
      await page.locator('details:has(#recordingFolder) > summary').click()
      await page.click('#viewRepeats')
      await page.waitForSelector('#repeatRows tr')
      assert.equal(await page.locator('#repeatRows tr').count(),6)
      await page.fill('#repeatQuery','Test Programme 0')
      assert.deepEqual(await page.locator('#repeatRows td').allTextContents(),['testprogramme0','episode2'])
      await page.fill('#repeatQuery','No match here')
      assert.equal(await page.innerText('#repeatStatus'),'No matching entries')
      await page.keyboard.press('Escape')
      await page.waitForSelector('#repeatViewer',{state:'hidden'})
      const repeatsRoute=safeUrl+'&history=1'
      await page.route(repeatsRoute,route=>route.fulfill({contentType:'text/plain; charset=utf-8',
        body:Array.from({length:3152},(_,i)=>i===3151?'<b>last</b>#Finale#2':'show#episode'+i).join('\n')}))
      await page.click('#viewRepeats')
      await page.waitForSelector('#repeatRows tr')
      assert.equal(await page.innerText('#repeatStatus'),'1–100 of 3152')
      await page.click('#repeatNext')
      assert.equal(await page.innerText('#repeatStatus'),'101–200 of 3152')
      await page.click('#repeatPrev')
      assert.equal(await page.locator('#repeatPrev').isDisabled(),true)
      await page.fill('#repeatQuery','FINALE')
      assert.deepEqual(await page.locator('#repeatRows td').allTextContents(),['<b>last</b>','Finale#2'])
      assert.equal(await page.locator('#repeatRows b').count(),0)
      await page.click('#repeatClose')
      await page.unroute(repeatsRoute)
      assert.equal(page.url(),safeUrl)
      assert.equal(await page.inputValue('[name=cfg_tzoffset]'),'45')
      assert.equal(await page.isChecked('[name=cfg_repeatpruneml]'),false)
      assert.equal(await page.isChecked('[name=cfg_dcredits]'),true)
      assert.equal(await page.locator('[name=cfg_captures]').count(),0)
      await Promise.all([page.waitForNavigation(),page.click('#safeEdit input[type=submit]')])
      const persisted=fs.readFileSync(profile,'utf8')
      for(const entry of ['<tzoffset>+0045</tzoffset>','series#onetwo','series#one','series#two'])
        assert.ok(persisted.includes(entry),entry)
      assert.match(await page.locator('#safeRows summary').allTextContents().then(values=>values.join(' ')),/1 channel/)
      for(const tag of ['logdays','xmlroll','seconds','captures','charset','repeattag'])
        assert.ok(!persisted.includes('<'+tag),tag)
      const historyResponse=await page.request.get(safeUrl+'&history=1')
      assert.match(await historyResponse.text(),/testprogramme0#episode2/)
      const saved=fs.readFileSync(profile)
      await preview(xml.replace('::600::','::bad::'))
      assert.match(await page.innerText('body'),/Invalid SafeXMLTV source/)
      assert.deepEqual(fs.readFileSync(profile),saved)
      await page.goto(safeUrl)
      assert.equal(await page.inputValue('[name=url0]'),'http://xmltv.net/xml_files/Melbourne.xml')
      await page.locator('#safeRows td:nth-child(4) summary:visible').click()
      await page.getByText('Edit channel map',{exact:true}).click()
      assert.equal(await page.inputValue('select[name=source]'),'xmltv.net')
      const pickFeed=async source=>{
        await page.selectOption('select[name=source]',source)
        await Promise.all([page.waitForNavigation(),page.getByText('Open source',{exact:true}).click()])
      }
      assert.deepEqual(await page.locator('select[name=source] option').allTextContents(),['XMLTV.net','EPG from Broadcast'])
      await pickFeed('epgscan\\broadcast')
      const uploadFeed=async content=>{
        await page.setInputFiles('input[name=file]',file('source.xml',content))
        await Promise.all([page.waitForNavigation(),page.getByText('Load file',{exact:true}).click()])
      }
      const sampleFeed='<tv><channel id="1"><display-name>ABC TV</display-name></channel>'+
        '<channel id="xyz"><display-name>Unknown station</display-name></channel>'+
        Array.from({length:12},(_,i)=>'<programme channel="1" start="'+stamp(now+(i+1)*3600000)+'" stop="'+stamp(now+(i+2)*3600000)+'"><title>Test programme '+i+'</title><sub-title>Episode 2</sub-title></programme>').join('')+'</tv>'
      await page.setInputFiles('input[name=file]',[file('a.xml',sampleFeed),file('b.xml','<tv><channel id="2"><display-name>Unmapped</display-name></channel></tv>')])
      await Promise.all([page.waitForNavigation(),page.getByText('Load file',{exact:true}).click()])
      assert.equal(await page.locator('#feedMap').count(),0)
      assert.match(await page.innerText('#feedPreview'),/12 current or future programmes matched/)
      assert.match(await page.innerText('body'),/Skipped unknown or ambiguous service IDs: .*xyz/)
      const tunedName=(await page.locator('#feedPreview tbody tr td').nth(4).innerText()).trim()
      assert.ok(tunedName)
      await pickFeed('xmltv.net')
      assert.ok(await page.getByText('Download XMLTV',{exact:true}).isVisible())
      assert.equal(await page.locator('#feedPreview').count(),0)
      await uploadFeed(sampleFeed)
      await page.fill('[name=target0]',tunedName)
      await page.fill('[name=minutes0]','-15')
      await Promise.all([page.waitForNavigation(),page.click('#feedMap button[type=submit]')])
      assert.match(await page.innerText('#feedPreview'),/12 current or future programmes matched/)
      assert.equal(await page.inputValue('[name=minutes0]'),'-15')
      assert.match(await page.innerText('#feedMap'),/ABC TV/)
      assert.match(await page.innerText('#feedMap'),/Skipped/)
      await page.screenshot({path:path.join(out,'SafeXMLTVSources.png'),fullPage:true})
      await uploadFeed('<tv/>')
      assert.match(await page.innerText('body'),/Showing cached listings/)
      assert.match(await page.innerText('#feedPreview'),/Test Programme 0/)
      await pickFeed('epgscan\\broadcast')
      assert.equal(await page.locator('#feedMap').count(),0)
      assert.deepEqual(fs.existsSync(guidePath)?fs.readFileSync(guidePath):null,before)
      await page.getByText('Preview merged guide',{exact:true}).click()
      assert.match(await page.innerText('#mergedGuide'),/13 programmes/)
      assert.match(await page.innerText('#mergedGuide'),/Test Programme 0 · Repeat/)
      await page.locator('#mergedGuide button.programmeInfo').first().click()
      await page.locator('#mergedGuide .infoDialog:visible button').click()
      await capture('SafeXMLTVMerged')
      const exported=await page.request.get(base+'/servlet/SafeFeeds?action=export')
      const guideXml=await exported.text()
      assert.equal((guideXml.match(/<programme /g)||[]).length,13)
      assert.match(guideXml,/<previously-shown/)
      assert.match(guideXml,/<sub-title>Episode 2/)
      assert.ok(!fs.existsSync(path.join(process.env.RUNNER_TEMP,'safe-output-ci.xml')))
      console.log('SafeXMLTV repeat folder, export and merged preview passed')
      console.log('SafeXMLTV automatic broadcast matching, external mapping, preview and per-source cache fallback passed')
      assert.deepEqual(fs.existsSync(guidePath)?fs.readFileSync(guidePath):null,before)
      await page.goto(base+'/servlet/EpgDataRes?action=16')
      assert.equal(await page.locator('h1').innerText(),'EPG Sources')
      assert.equal(await page.locator('a[href="/servlet/SafeXMLTV"],[name=sourceType],[name=safeFile],[name=httpURL],[name=httpProxyServer],[name=fileDIR]').count(),0)
      assert.equal(await page.locator('#safeEdit [name=scheduleHour]').count(),1)
      assert.equal(await page.locator('#safeEdit input[type=submit]').count(),1)
      assert.equal(await page.locator('#safeEdit section').last().getAttribute('id'),'safeDestinations')
      await capture('GuideSourceChoices')
      // Hold the navigation open as a tuner would, and simulate two multiplex updates.
      const idle=await page.request.get(base+'/servlet/SafeFeeds?action=scanProgress&scanId='+('0'.repeat(32)))
      assert.equal(idle.status(),204)
      const scanPattern=/\/servlet\/SafeFeeds\?action=scan(Progress)?&scanId=/
      let releaseScan,scanId,updates=0
      const pendingScan=new Promise(resolve=>{releaseScan=resolve})
      await page.route(scanPattern,async route=>{
        const req=route.request(),params=new URL(req.url()).searchParams
        if(req.method()==='POST'){
          scanId=params.get('scanId')
          await pendingScan
          await route.fulfill({status:303,headers:{location:safeUrl}})
        }else{
          const valid=scanId&&params.get('scanId')===scanId
          await route.fulfill({contentType:'text/plain',body:valid?(++updates===1?'0 5 191625':'1 5 226500,177500'):'pending'})
        }
      })
      // Playwright locators wait for pending navigation. Inspect the current document
      // directly while the real form submission is still waiting for its response.
      const session=await page.context().newCDPSession(page)
      try{
        const {result}=await session.send('Runtime.evaluate',{awaitPromise:true,returnByValue:true,expression:`
          (async()=>{
            const row=document.querySelector('#safeRows tr[data-operation=scan]')
            const button=row.querySelector('[data-do=run]')
            button.click()
            for(let i=0;i<80;i++){
              if(row.querySelector('progress')?.value===1)break
              await new Promise(resolve=>setTimeout(resolve,100))
            }
            const bar=row.querySelector('progress')
            return [bar?.value,bar?.max,button.disabled,row.querySelector('.guideScan span')?.textContent]
          })()`})
        assert.deepEqual(result.value,[1,5,true,'Scanning 226500, 177500 kHz · 1 of 5 completed'],JSON.stringify({result,updates,scanId}))
        const shot=await session.send('Page.captureScreenshot',{format:'png'})
        fs.writeFileSync(path.join(out,'BroadcastProgress.png'),Buffer.from(shot.data,'base64'))
      }finally{
        const finished=scanId?page.waitForNavigation():null
        releaseScan()
        await finished
        await session.detach()
        await page.unroute(scanPattern)
      }
      assert.equal(await page.locator('.guideScan').count(),0)
      console.log('Broadcast Run Now shows live progress during navigation')
      await page.click('#safeAdd')
      await page.selectOption('[name=kind2]','broadcast')
      await page.selectOption('[name=s2_4]','Match')
      await page.locator('#safeRows [data-do=toggle]').last().click()
      const saveSources=()=>Promise.all([page.waitForNavigation(),page.click('#safeEdit input[type=submit]')])
      await saveSources()
      assert.deepEqual(await sourceLabels(),['XMLTV.net','EPG from Broadcast','EPG from Broadcast #2'])
      assert.equal(await page.inputValue('[name=s1_4]'),'Description')
      assert.equal(await page.inputValue('[name=s2_4]'),'Match')
      assert.ok(await page.locator('#safeRows [data-do=run]').last().isDisabled())
      await page.locator('#safeRows [aria-label=Enable]').click()
      await saveSources()
      assert.ok(await page.locator('#safeRows [data-do=run]').last().isEnabled())
      await page.locator('#safeRows [data-do=remove]').last().click()
      await saveSources()
      console.log('Independent broadcast methods and enabled state passed')
      await page.goto(base+'/settings.html')
      console.log('SafeXMLTV preview, edits, maps, history, persistence and invalid config isolation passed')
    }
    const sys=base+'/servlet/SystemDataRes?action='
    const epg=base+'/servlet/EpgDataRes?action='
    for(const [url,field] of [[sys+'08','name'],[sys+'27','pattern'],[sys+'41','email.to'],[epg+'16','scheduleHour'],[sys+'02','schedule.buffer.start'],[sys+'45','file'],[sys+'19','theme']]){
      await page.goto(url)
      assert.ok(await page.locator('[name="'+field+'"]').first().isEnabled(),field)
    }
    for(const [url,title] of [[sys+'04','Device Selection'],[sys+'06','Auto Delete List'],[sys+'','System Info'],[sys+'41','Email Notifications'],[sys+'02','General Options'],[epg+'02','EPG Data Report'],[base+'/servlet/EpgAutoAddDataRes?action=05','EPG Match Lists'],[base+'/servlet/ChannelDataRes','Channel List']]){
      await page.goto(url)
      assert.equal(await page.locator('h1').count(),1,title)
      assert.equal(await page.locator('h1').innerText(),title)
      const table=page.locator('main .standardTable,.desktopList .leafTable').first()
      assert.ok(await table.evaluate(e=>e.getBoundingClientRect().width>=document.querySelector('nav').getBoundingClientRect().width*.9),title+' table must use the available page width')
      await capture(title.replaceAll(' ',''))
    }
    // Compare actual banner style to Quick Search in both density modes.
    const headingStyle=async()=>{
      const h=page.locator('.pageHeading')
      assert.equal(await h.count(),1,page.url())
      assert.equal(await h.locator(':scope > h1').count(),1,page.url())
      assert.ok(await h.isVisible(),page.url())
      // Compare resting headings. Previous clicks may leave the pointer over a banner.
      await page.mouse.move(0,0)
      return h.evaluate(async e=>{
        await new Promise(resolve=>requestAnimationFrame(resolve))
        await Promise.allSettled(e.getAnimations().filter(a=>a instanceof CSSTransition).map(a=>a.finished))
        const c=getComputedStyle(e), t=getComputedStyle(e.querySelector('h1'))
        const rect=e.getBoundingClientRect(), nav=document.querySelector('nav').getBoundingClientRect()
        return {background:c.backgroundColor,padding:c.padding,radius:c.borderRadius,shadow:c.boxShadow,
          font:t.fontSize,weight:t.fontWeight,lineHeight:t.lineHeight,color:t.color,
          aligned:Math.abs(rect.left-nav.left)<=2&&Math.abs(rect.width-nav.width)<=2}
      })
    }
    const desktopTitles=[base,base+'/servlet/ScheduleDataRes',epg+'now',base+'/settings.html',
      epg+'04',sys+'27',sys+'40',sys+'',sys+'02',sys+'04',sys+'06',sys+'08',sys+'19',sys+'41',sys+'45',
      epg+'02',epg+'16',base+'/servlet/ChannelDataRes',base+'/servlet/EpgAutoAddDataRes?action=01',
      base+'/servlet/EpgAutoAddDataRes?action=05',base+'/servlet/EpgAutoAddDataRes?action=33',
      base+'/servlet/EpgAutoAddDataRes?action=36',base+'/servlet/TaskManagementDataRes',
      base+'/servlet/TaskManagementDataRes?action=05']
    for(const compact of [false,true]){
      await page.goto(epg+'22')
      if(await page.locator('body').evaluate(e=>e.classList.contains('compact'))!==compact)await page.click('nav button')
      const expected=await headingStyle()
      assert.ok(expected.aligned)
      for(const url of desktopTitles){
        await page.goto(url)
        assert.deepEqual(await headingStyle(),expected,url+' must use the same heading treatment')
      }
    }
    await page.click('nav button')
    console.log('Shared page title geometry and typography passed in normal and compact modes')
    // Edge may serialize end alignment differently. Check the actual geometry,
    // not the spelling of its computed CSS value.
    const rightAligned=async locator=>locator.evaluate(e=>{
      const last=Array.from(e.children).filter(x=>x.getBoundingClientRect().width>0 && getComputedStyle(x).visibility!=='hidden').at(-1)
      if(!last)return false
      const gap=e.getBoundingClientRect().right-last.getBoundingClientRect().right
      const inset=parseFloat(getComputedStyle(e).paddingRight)||0
      return Math.abs(gap-inset)<=3
    })
    for(const url of [sys+'08',base+'/servlet/ChannelDataRes',base+'/servlet/EpgAutoAddDataRes?action=01',base+'/servlet/EpgAutoAddDataRes?action=05']){
      await page.goto(url)
      const footer=page.locator('.transferFooter')
      assert.equal(await footer.count(),1,url)
      assert.equal(await footer.locator('a.transferLink').count(),2,url)
      assert.ok(await rightAligned(footer),url+' transfer links must be right aligned')
      assert.ok(await footer.locator('a').first().evaluate(e=>getComputedStyle(e).borderTopWidth==='0px'))
    }
    {
      const channelSetup=base+'/servlet/ChannelDataRes'
      await page.goto(channelSetup+'?action=01')
      await page.mouse.move(1,1)
      const picker=page.locator('.locationPicker')
      assert.equal(await picker.evaluate(e=>getComputedStyle(e).backgroundColor),'rgb(255, 255, 255)')
      assert.equal(await picker.getByRole('button',{name:'Update frequency list'}).count(),1)
      assert.equal(await picker.locator('button').filter({hasText:'Scan frequency'}).count(),1)
      assert.match(await picker.innerText(),/ACMA .* Australian regions/)
      const australia=picker.locator('a.locationRow').filter({hasText:'Australia'})
      await capture('ChannelCountries')
      await australia.hover()
      assert.equal(await australia.evaluate(e=>getComputedStyle(e).backgroundColor),'rgb(191, 225, 255)')
      await australia.click()
      await page.locator('#locationSearch').fill('Melbourne')
      const melbourne=picker.getByRole('link',{name:'Melbourne',exact:true})
      await melbourne.focus()
      await melbourne.press('Enter')
      await page.locator('.locationPicker button.locationRow').first().waitFor()
      assert.equal(await page.locator('.pageBack').getAttribute('href').then(h=>new URL(h,base).searchParams.get('action')),'02')
      const nine=picker.locator('button.locationRow').filter({hasText:'191625 kHz'})
      assert.match(await nine.getAttribute('formaction'),/action=04&freq=191625&band=7/)
      await capture('ChannelStations')
      await page.locator('.pageBack').click()
      await page.locator('#locationSearch').waitFor()
    }
    // A shared multiplex is scanned once. No physical tuner is required here.
    await page.goto(base+'/servlet/ChannelDataRes')
    {
      const scanUrl=base+'/servlet/ChannelDataRes?action=08'
      await page.mouse.move(1,1)
      const dataRows=page.locator('tr:has(>td.channelInfo)')
      const colour=row=>row.evaluate(el=>getComputedStyle(el).backgroundColor)
      const initial=[await colour(dataRows.nth(0)),await colour(dataRows.nth(1))]
      assert.notEqual(initial[0],initial[1])
      for(const index of [0,1]){
        const row=dataRows.nth(index)
        await row.hover()
        assert.equal(await colour(row),'rgb(191, 225, 255)')
        await page.mouse.move(1,1)
        assert.equal(await colour(row),initial[index])
      }
      let requests=0
      await page.route(scanUrl,async route=>{
        requests++
        assert.equal(route.request().method(),'POST')
        assert.equal(route.request().postData(),'freq=226500&band=7')
        await route.fulfill({contentType:'application/xml',body:'<results><row name="ABC TV" service="1" before="512 / 650" after="512 / 651" change="test"/></results>'})
      })
      await page.locator('a[href$="ChannelDataRes?action=08"]').click()
      await page.locator('#pidApply:enabled').waitFor()
      assert.equal(requests,1)
      assert.match(await page.locator('#pidStatus').innerText(),/1 of 1 frequencies/)
      await page.locator('#pidRows input').uncheck()
      assert.ok(await page.locator('#pidApply').isDisabled())
      await page.locator('#pidDone').click()
      await page.unroute(scanUrl)
    }
    await page.goto(sys+'45')
    assert.equal(await page.getByText('Settings and Options Backup',{exact:true}).count(),0)
    for(const url of [sys+'02',epg+'16',epg+'22']){
      await page.goto(url)
      assert.ok(await page.locator('.formFooter input[type=submit]').first().isVisible(),url)
      assert.ok(await rightAligned(page.locator('.formFooter').first()),url+' submit must be right aligned')
    }
    assert.ok(await page.locator('.pageNote').isVisible())
    await page.goto(sys+'08')
    assert.ok(await rightAligned(page.locator('.headingForm')))
    assert.ok(await rightAligned(page.locator('.formFooter')))
    const taskGuide=page.locator('#taskGuide')
    assert.ok(await taskGuide.isHidden())
    assert.doesNotMatch(await page.innerText('body'),/See note below|Task information and important notes/)
    const taskHelp=page.getByRole('button',{name:'Task options help'})
    await taskHelp.click()
    assert.match(await taskGuide.innerText(),/at least 20 concurrent tasks/)
    await taskGuide.getByRole('button',{name:'Close'}).click()
    assert.ok(await taskGuide.isHidden())
    await taskHelp.click()
    await page.keyboard.press('Escape')
    await taskGuide.waitFor({state:'hidden'})
    await capture('Tasks')
    for(const [url,title] of [[base+'/servlet/EpgAutoAddDataRes?action=36','Watch List'],[base+'/servlet/EpgAutoAddDataRes?action=33','Edit Watch List'],[base+'/servlet/TaskManagementDataRes','Active Tasks'],[base+'/servlet/TaskManagementDataRes?action=05','Archived Tasks']]){
      await page.goto(url)
      assert.equal(await page.locator('main h1').innerText(),title)
      assert.ok(await page.locator('main .standardTable').evaluate(e=>e.getBoundingClientRect().width>=document.querySelector('nav').getBoundingClientRect().width*.9))
      await capture(title.replaceAll(' ',''))
    }
    await page.goto(sys+'')
    assert.ok(await page.locator('.producerFooter img').evaluate(e=>e.getBoundingClientRect().width<=25 && e.getBoundingClientRect().height<=25))
    await page.goto(epg+'16')
    assert.ok(await page.locator('#safeAdd').isVisible())
    await page.goto(sys+'19')
    assert.equal(await page.locator('main .pageHeading a[href*="ApplyTransformRes"]').count(),1)
    assert.equal(await page.locator('main .band h2').allTextContents().then(x=>x.map(s=>s.trim()).join('|')),'Theme Settings|Browser Agent to Theme Mapping')
    assert.ok(await rightAligned(page.locator('.themeMappingForm')))
    assert.equal(await page.locator('main details').count(),0)
    await page.click('button.helpIcon[aria-controls="mappingGuide"]')
    assert.match(await page.innerText('#mappingGuide'),/longest matching substring/)
    await page.click('#mappingGuide button')
    await page.goto(sys+'45')
    for(const footer of await page.locator('.formFooter').all())assert.ok(await rightAligned(footer))
    assert.equal(await page.locator('.formFooter input[type=submit]').count(),3)
    assert.equal(await page.locator('form[name=legacyImport] input[type=submit][value="Import SOF"]').count(),1)
    await page.goto(epg+'16')
    assert.ok(await page.locator('#safeRows').isVisible())
    assert.equal(await page.getByText('General Options',{exact:true}).count(),0)
    await page.goto(base+'/servlet/TaskManagementDataRes')
    assert.ok(await page.locator('.taskStatusTable th').nth(2).evaluate(e=>e.getBoundingClientRect().width>=150))
    await page.goto(sys+'19')
    const keyboardTheme=page.locator('.themeSettingsTable select[name=theme]')
    const submit=async selector=>{
      await Promise.all([page.waitForNavigation(),page.locator(selector).first().click()])
    }
    {
      const file=path.join(data,'listener.json')
      await page.goto(base+'/settings.html')
      await page.getByRole('link',{name:'Network Access'}).click()
      assert.equal(await page.inputValue('#localPort'),'8420')
      await page.click('button.helpIcon[aria-controls="recoveryGuide"]')
      assert.match(await page.innerText('#recoveryGuide'),/listener\.json\.bak/)
      await page.click('#recoveryGuide button')
      assert.ok(await page.locator('#lanFields').isHidden())
      const oldRevision=await page.inputValue('input[name=revision]')
      const endpoint=sys+'network'
      const send=(form,origin=base)=>page.request.post(endpoint,{headers:{Origin:origin},form:{
        networkForm:'1',revision:oldRevision,localPort:'8420',...form}})
      assert.equal((await send({},'http://example.invalid')).status(),403)
      assert.match(await (await send({lan:'1',address:'192.168.1.10',webRules:'0.0.0.0/0 = WWW',httpsPort:'8443'})).text(),/Changes were not saved/)
      assert.match(await (await send({lan:'1',address:'192.168.1.10',webRules:'# 192.168.* = WWW\n\n',httpsPort:'8443'})).text(),/Enter at least one web access rule/)
      assert.match(await (await send({lan:'1',address:'192.168.1.10',webRules:'192.168.* = RRW # invalid rights',httpsPort:'8443'})).text(),/Changes were not saved/)
      assert.match(await (await send({localPort:'65536'})).text(),/Changes were not saved/)
      assert.ok(!fs.existsSync(file))
      await page.check('#lan')
      assert.ok(await page.locator('#lanFields').isVisible())
      assert.equal(await page.isChecked('#manageFirewall'),false)
      assert.equal(await page.inputValue('#firewallSubnet'),'')
      assert.match(await (await send({lan:'1',address:'192.168.1.10',webRules:'192.168.* = RRR',httpsPort:'8443',manageFirewall:'1',firewallSubnet:'0.0.0.0/0'})).text(),/Enter a firewall subnet/)
      assert.ok(!fs.existsSync(file))
      assert.equal(await page.inputValue('#certificate'),'auto')
      await page.check('#allAddresses')
      assert.ok(await page.locator('input[name=address]:checked').count()>0)
      assert.equal(await page.locator('input[name=address]:not(:checked)').count(),0)
      assert.equal(await page.locator('#clients').count(),0)
      await page.fill('#webRules','192.168.0.0/16 = RRR\n192.168.1.* = WWW')
      assert.equal(await page.locator('#webRules').locator('..').locator(':scope > *').count(),3)
      await page.locator('#webRulesHelp.helpIcon[aria-controls="webRulesGuide"]').press('Enter')
      assert.match(await page.innerText('#webRulesGuide'),/most specific match wins/)
      assert.match(await page.innerText('#webRulesGuide'),/# Work Laptop/)
      await page.click('#webRulesGuide button')
      assert.ok(await page.locator('#webRulesGuide').isHidden())
      await capture('NetworkAccess')
      await page.uncheck('#lan')
      await page.fill('#localPort','18420')
      await submit('.networkAccess button[type=submit]')
      assert.match(await page.innerText('.networkAccess .pending'),/localhost:18420/)
      const saved=()=>JSON.parse(fs.readFileSync(file,'utf8'))
      assert.equal(saved().LocalPort,18420)
      assert.equal(saved().Address,'')
      assert.match(await (await send({localPort:'18421'})).text(),/Reload the page/)
      assert.equal(saved().LocalPort,18420)
      await page.fill('#localPort','8420')
      await submit('.networkAccess button[type=submit]')
      assert.equal(saved().LocalPort,8420)
      assert.equal(JSON.parse(fs.readFileSync(file+'.bak','utf8')).LocalPort,18420)
      assert.equal(await page.locator('.networkAccess .pending').count(),0)
      console.log('Local network settings, origin checks, invalid input, pending restart and backup passed')
    }
    await page.click('nav a[href="/settings.html"]')
    const networkIcon=page.locator('.setting[href*="action=network"] img')
    assert.equal(await networkIcon.getAttribute('src'),'/images/modern/network.svg')
    await networkIcon.evaluate(i=>i.decode())
    assert.ok(await networkIcon.evaluate(i=>i.naturalWidth>0))
    await page.locator('.setting[href*="action=36"]').filter({hasText:'Watch List'}).click()
    assert.equal(await page.innerText('nav a.sel'),'Settings')
    assert.equal(await page.innerText('main h1'),'Watch List')
    await page.click('main a[href*="action=33"]')
    assert.equal(await page.innerText('main h1'),'Edit Watch List')
    await page.click('.pageBack')
    assert.equal(await page.innerText('main h1'),'Watch List')
    await page.click('.pageBack')
    assert.equal(page.url(),base+'/settings.html')
    await page.goto(sys+'')
    assert.doesNotMatch(await page.innerText('body'),/Show Java Environment/)
    await page.click('a[href*="action=40"]')
    await page.getByText('No running producers').waitFor()
    await page.goto(sys+'41')
    await page.mouse.move(1,1)
    assert.equal(await page.locator('.mailPanel').evaluate(e=>getComputedStyle(e).backgroundColor),'rgb(255, 255, 255)')
    assert.equal(await page.locator('.mailRows').count(),2)
    assert.equal(await page.getByText('EPG Update Report',{exact:true}).count(),1)
    assert.equal(await page.locator('input[name="email.send.epgloaded"]').count(),0)
    for(const table of await page.locator('.mailRows').all()){
      const shades=await table.locator('tbody tr').evaluateAll(rows=>rows.map(r=>getComputedStyle(r).backgroundColor))
      const events=await table.locator('input[name="email.send.xmltv"]').count()
      if(events)assert.equal(shades.length,6)
      else assert.ok(shades.length>=7)
      shades.forEach(shade=>assert.equal(shade,'rgb(255, 255, 255)'))
    }
    assert.ok(await rightAligned(page.locator('form.testEmail')))
    assert.ok(await page.getByRole('button',{name:'Send Test Email'}).isVisible())
    assert.ok(await page.locator('.mailPanel .formFooter > .primary').evaluateAll(buttons=>{
      const [apply,test]=buttons.map(b=>b.getBoundingClientRect())
      return apply.width===test.width && apply.height===test.height && apply.right===test.right
    }))
    assert.equal(await page.locator('form.testEmail').getAttribute('method'),'post')
    await page.goto(sys+'02')
    const artPathBox=await page.locator('input[name="capture_art.path.details"]').boundingBox()
    const artButtonBox=await page.locator('#refreshArt').boundingBox()
    assert.ok(artButtonBox.x>=artPathBox.x+artPathBox.width &&
      Math.abs(artButtonBox.y+artButtonBox.height/2-artPathBox.y-artPathBox.height/2)<3,
      'Refresh NFO artwork must sit to the right of the path on the same row')
    assert.doesNotMatch(await page.innerText('body'),/Enable cleanup|Uses saved paths|Daily checks allow/)
    const cleanupBox=page.getByRole('checkbox',{name:'Auto remove orphaned capture episode XML/NFO files'})
    assert.equal(await page.locator('label[for="cleanupMetadata"]').evaluate(label=>{
      const range=document.createRange()
      range.selectNodeContents(label)
      return range.getClientRects().length
    }),1,'Cleanup label should fit on one line at desktop width')
    const oldCheck=await cleanupBox.isChecked()
    await page.locator('label[for="cleanupMetadata"]').click()
    assert.equal(await cleanupBox.isChecked(),!oldCheck)
    await cleanupBox.click()
    for(const [key,phrase] of [['capture_art.path.details','View detailed report'],['capture.cleanup.metadata','at least 24 hours']]){
      const row=page.locator('tr').filter({has:page.locator('input[name="'+key+'"]')}).last()
      const [popup]=await Promise.all([page.waitForEvent('popup'),row.locator('button.helpIcon[type="button"]').press('Enter')])
      await popup.locator('body.helpPage').waitFor()
      assert.ok((await popup.innerText('body')).includes(phrase))
      await popup.close()
    }
    await page.locator('#refreshArt').click()
    await page.waitForFunction(()=>document.querySelector('#artResult')?.textContent.includes('Save an available') || document.querySelector('#artResult')?.textContent.includes('updated'),null,{timeout:6000})
    await page.goto(sys+'41')
    const [help]=await Promise.all([page.waitForEvent('popup'),page.evaluate(()=>{showHelp('capture_epnfo.path.details')})])
    await help.locator('body.helpPage').waitFor()
    assert.ok(await help.evaluate(()=>document.documentElement.scrollWidth<=innerWidth))
    await help.close()
    fs.mkdirSync(path.join(data,'Recordings'),{recursive:true})
    await page.goto(base+'/servlet/FileManagementDataRes')
    await page.locator('.pageHeading select[name=sort]').waitFor()
    await page.click('.pageBack')
    await page.getByText('Capture Paths',{exact:true}).waitFor()
    await page.goto(sys+'19')
    const logoDir=path.join(data,'Station logos')
    fs.mkdirSync(logoDir,{recursive:true})
    const logoBytes=await page.locator('.pageHeading').first().screenshot()
    fs.writeFileSync(path.join(logoDir,'ABC TV.PNG'),logoBytes)
    fs.writeFileSync(path.join(logoDir,'Seven.png'),'invalid image contents')
    fs.writeFileSync(path.join(logoDir,'Unlisted.png'),logoBytes)
    assert.equal(await page.inputValue('#logoFolder'),'')
    await page.fill('#logoFolder',logoDir)
    await submit('input[type=submit]')
    await page.goto(epg+'04')
    await page.selectOption('select[name=wsChannel]','ABC TV')
    await page.selectOption('select[name=epgChannel]','0')
    await submit('.mapForm button')
    {
      const toggle=page.locator('button.channelLogoButton')
      async function checkLogoBackground(logo){
        assert.deepEqual(await logo.evaluate(img=>{
          const style=getComputedStyle(img)
          return [style.backgroundColor,style.backgroundImage]
        }),['rgba(0, 0, 0, 0)','none'],'Channel logos should show the underlying row colour')
      }
      async function checkLogoButton(on){
        assert.equal(await toggle.textContent(),on?'Hide Logos':'Show Logos')
        assert.equal(await toggle.getAttribute('aria-pressed'),String(on))
        assert.equal(await toggle.evaluate(b=>b.classList.contains('primary')),false)
        await toggle.evaluate(async b=>{
          const classic=!document.body.classList.contains('modern')
          const style=getComputedStyle(b,'::before')
          const artwork=classic?style.backgroundImage:style.maskImage
          const theme=classic?'classic':'modern'
          if(!artwork.includes('/images/'+theme+'/logos.svg'))throw Error('Wrong logo toggle artwork')
          const image=new Image()
          image.src=artwork.slice(5,-2)
          await image.decode()
        })
        assert.ok(await toggle.evaluate(b=>{
          if(b.closest('.guideLogoBar'))
            return Math.abs(b.getBoundingClientRect().right-document.querySelector('nav').getBoundingClientRect().right)<1
          return b.closest('.flex') ? !b.previousElementSibling : b.previousElementSibling?.matches('h1')
        }))
      }
      const views=[[epg+'04','.dataList td'],[epg+'12&scrollto=-1','#mainTable th'],
        [epg+'now','#nowNext b']]
      for(const [url,selector] of views){
        await page.goto(url)
        await toggle.waitFor({timeout:5000})
        await checkLogoButton(false)
        assert.equal(await page.locator('.channelBadge').count(),0)
        await toggle.click()
        const logo=page.locator(selector+' img.channelBadge')
        await logo.first().waitFor({timeout:5000})
        await checkLogoBackground(logo.first())
        assert.equal(await logo.count(),1)
        assert.match(await logo.first().getAttribute('src'),/ABC%20TV/)
        await page.reload()
        await checkLogoButton(true)
        await logo.first().waitFor({timeout:5000})
      }
      await page.goto(base+'/servlet/ChannelDataRes')
      const logoButton=page.locator('.pageHeading .flex > button.channelLogoButton:first-child')
      await logoButton.waitFor({timeout:5000})
      assert.equal(await logoButton.textContent(),'Show Logos')
      assert.match(await logoButton.evaluate(b=>b.nextElementSibling.textContent),/Auto-Scan/i)
      await logoButton.click()
      await page.locator('.channelName img.channelBadge').first().waitFor({timeout:5000})
      await checkLogoBackground(page.locator('.channelName img.channelBadge').first())
      await page.reload()
      assert.equal(await logoButton.textContent(),'Hide Logos')
      assert.equal(await logoButton.getAttribute('aria-pressed'),'true')
      assert.equal(await logoButton.evaluate(b=>b.classList.contains('primary')),false)
      await logoButton.click()
      assert.equal(await logoButton.getAttribute('aria-pressed'),'false')
      assert.equal(await page.locator('.channelBadge').count(),0)
      await page.goto(base+'/servlet/ScheduleDataRes')
      const scheduled=page.locator('.scheduleChannel').first()
      const scheduledName=await scheduled.innerText()
      const testImage=path.join(logoDir,scheduledName+'.png')
      const original=fs.existsSync(testImage)?fs.readFileSync(testImage):null
      fs.writeFileSync(testImage,logoBytes)
      await checkLogoButton(false)
      await toggle.click()
      await scheduled.locator('img.channelBadge').waitFor({timeout:5000})
      await checkLogoBackground(scheduled.locator('img.channelBadge'))
      await page.reload()
      await checkLogoButton(true)
      await scheduled.locator('img.channelBadge').waitFor({timeout:5000})
      await toggle.click()
      // Use the real schedule markup for both Home sections without requiring a tuner.
      const table=await scheduled.evaluate(cell=>cell.closest('.scheduletable').outerHTML)
      await page.goto(base)
      await checkLogoButton(false)
      assert.equal(await page.locator('#homeHeading > button.channelLogoButton').count(),1)
      await page.evaluate(html=>{
        for(const section of document.querySelectorAll('main > section:nth-of-type(-n+2)')){
          section.querySelector('.scroll,.pad').outerHTML=html
        }
      },table)
      await toggle.click()
      await checkLogoButton(true)
      for(const index of [1,2])
        await page.locator('main > section:nth-of-type('+index+') .scheduleChannel img.channelBadge').first().waitFor({timeout:5000})
      await checkLogoBackground(page.locator('.scheduleChannel img.channelBadge').first())
      await page.reload()
      await checkLogoButton(true)
      await page.goto(base+'/servlet/ScheduleDataRes')
      await checkLogoButton(false)
      await page.goto(base)
      await checkLogoButton(true)
      await toggle.click()
      assert.equal(await page.locator('.channelBadge').count(),0)
      console.log('Home logos passed for both sections and independent browser preference')
      if(original)fs.writeFileSync(testImage,original)
      else fs.unlinkSync(testImage)
      for(const [url] of views.reverse()){
        await page.goto(url)
        await checkLogoButton(true)
        await toggle.click()
        assert.equal(await page.locator('.channelBadge').count(),0)
      }
      console.log('Individual browser channel logo switches and text fallback passed')
    }
    await page.click('a[href*="edit=0"]')
    await page.selectOption('select[name=wsChannel]','Seven')
    await submit('.mapForm button')
    assert.equal(await page.innerText('.dataList tbody td:first-child'),'Seven')
    page.once('dialog',d=>d.accept())
    await submit('a[href*="action=07&id="]')
    assert.equal(await page.locator('.dataList tbody tr').count(),0)
    console.log('Watch List, producers, help, single capture path and mapping edits passed')
    for(const [url,field,value] of [[sys+'02','schedule.buffer.start','8'],[sys+'41','email.server.address','smtp.example.test'],[epg+'16','scheduleHour','15'],[sys+'27','minSpaceHard','150']]){
      await page.goto(url)
      const input=page.locator('input[name="'+field+'"]')
      await input.fill(value)
      await submit('input[type=submit]')
      await page.reload()
      assert.equal(await input.inputValue(),value,field)
    }
    await page.goto(sys+'02')
    await capture('GeneralOptions')
    const generalTicks=['schedule.overlap','epg.showunlinked','schedule.aachan','schedule.aarpt',
      'guide.item.cfmatch.inexact','guide.item.igmatch.inexact','filebrowser.showwsplay','security.captcha','capture.cleanup.metadata']
    const tickFor=name=>page.locator('input[type=checkbox][name="'+name+'"]')
    for(const name of generalTicks){
      assert.ok(await tickFor(name).isVisible(),name)
      assert.equal(await tickFor(name).evaluate(el=>el.labels.length),1,name)
    }
    await tickFor('schedule.overlap').check()
    await tickFor('guide.item.cfmatch.inexact').check()
    await tickFor('schedule.aachan').uncheck()
    const options={'capture.deftype':'0','capture.capturefailedtimeout':'180','filebrowser.dirsattop':'0','security.accesslog':'1'}
    for(const [name,value] of Object.entries(options)) await page.selectOption('select[name="'+name+'"]',value)
    await page.fill('input[name="capture.ring.mib"]','96')
    await page.fill('input[name="autodel.keepfor"]','17')
    await submit('input[type=submit]')
    await page.reload()
    for(const [name,value] of Object.entries(options)) assert.equal(await page.inputValue('select[name="'+name+'"]'),value)
    assert.ok(await tickFor('schedule.overlap').isChecked())
    assert.ok(await tickFor('guide.item.cfmatch.inexact').isChecked())
    assert.equal(await tickFor('schedule.aachan').isChecked(),false)
    assert.equal(await page.inputValue('input[name="capture.ring.mib"]'),'96')
    assert.equal(await page.inputValue('input[name="autodel.keepfor"]'),'17')
    assert.ok(fs.existsSync(path.join(data,'access.log')))
    await page.goto(sys+'27')
    const pathGuide=page.locator('#pathGuide')
    assert.ok(await pathGuide.isHidden())
    await page.getByRole('button',{name:'Path settings and filename codes'}).click()
    await pathGuide.waitFor()
    assert.match(await pathGuide.locator('.pathHelp').innerText(),/AutoSelect/)
    await page.keyboard.press('Escape')
    await pathGuide.waitFor({state:'hidden'})
    assert.ok(await rightAligned(page.locator('.spaceSettings > div').last()),'Multiple Path Settings Update alignment')
    await page.fill('input[name=pattern]','%n - %c')
    await submit('form[name=newPattern] input[type=submit]')
    assert.match(await page.innerText('body'),/%n - %c/)
    assert.match(await page.innerText('body'),/My Program - Chan10/)
    assert.ok(await page.locator('a[href*="action=30"] img[src="/images/delete.png"]').count())
    await page.getByText('Add Path',{exact:true}).click()
    const browseFolder=async()=>{
      const [response]=await Promise.all([page.waitForResponse(r=>r.url()===base+'/capture-folder'),page.click('#browse')])
      assert.equal(response.status(),200)
      return response.json()
    }
    assert.deepEqual(await browseFolder(),{available:false})
    await page.getByText(/Windows picker unavailable/).waitFor()
    await page.locator('a[href*="action=31&dir="]').first().click()
    assert.match(await page.inputValue('#capturePath'),/^[A-Z]:\\$/i)
    // Run the packaged tray on Windows, substituting only the modal dialog.
    const selected=path.join(data,'Test & Video')
    fs.mkdirSync(selected)
    const xmlSource=path.join(selected,'Programmes & Listings.xmltv')
    fs.writeFileSync(xmlSource,'<tv/>')
    const tray=spawn(path.resolve('Windows/dist/TVSchedulerPro.exe'),['--tray'],
      {env:{...process.env,TVSP_TEST_FOLDER:selected,TVSP_TEST_XML:xmlSource,TVSP_TEST_FFMPEG:process.env.TVSP_FFMPEG},stdio:['ignore','pipe','inherit']})
    try {
      let output=''
      tray.stdout.on('data',b=>{output+=b.toString()})
      for(let n=0;n<60&&!output.includes('Tray connected')&&tray.exitCode===null;n++)await wait(200)
      assert.match(output,/Tray connected/)
      assert.match(output,/Folder picker ready/)
      assert.deepEqual(await browseFolder(),{available:true,path:selected})
      await page.getByText('Select Add Path to save this folder.').waitFor()
      assert.equal(await page.inputValue('#capturePath'),selected)
      await submit('form:has(#capturePath) button[type=submit]')
      assert.equal(page.url(),sys+'27')
      assert.ok((await page.innerText('body')).includes(selected))
      assert.match(await page.innerText('body'),/Free: [\d,]+ MB/)
      assert.ok(await page.locator('a[href*="action=28"] img[src="/images/up01.png"]').count())
      await capture('CapturePaths')
      await page.goto(sys+'02')
      assert.equal(await page.locator('#ffmpegPath').count(),0)
      await page.goto(base+'/settings.html')
      await page.getByRole('link',{name:'Remote Playback',exact:true}).click()
      assert.equal(await page.locator('h1').innerText(),'Remote Playback')
      const helperPath=page.locator('#ffmpegPath')
      const helperStatus=page.locator('#ffmpegStatus')
      const waitVersion=()=>helperStatus.filter({hasText:/Detected FFmpeg \S+/}).waitFor({timeout:10000})
      await waitVersion()
      assert.match(await helperStatus.locator('small').innerText(),/^Detected FFmpeg /)
      const ffmpegGuide=page.locator('#ffmpegGuide')
      assert.ok(await ffmpegGuide.isHidden())
      await page.locator('#ffmpegHelp.helpIcon[aria-controls="ffmpegGuide"]').press('Space')
      assert.match(await ffmpegGuide.innerText(),/Leave blank for automatic detection.*OneDrive.*tray app/)
      await ffmpegGuide.getByRole('button',{name:'Close'}).click()
      assert.ok(await ffmpegGuide.isHidden())
      assert.equal(await helperPath.inputValue(),'')
      assert.equal(await helperPath.getAttribute('placeholder'),process.env.TVSP_FFMPEG)
      const beforeInvalidPath=errors.length
      await helperPath.fill('ffmpeg.exe')
      await page.click('#checkFFmpeg')
      await helperStatus.filter({hasText:'full local path'}).waitFor()
      assert.equal(await helperStatus.locator('small').count(),0)
      // Only this deliberate invalid-path request should fail. Keep the
      // suite-wide assertion for every response outside this interaction.
      assert.deepEqual(errors.slice(beforeInvalidPath),['400 '+base+'/ffmpeg-version'])
      errors.pop()
      await page.click('#browseFFmpeg')
      await waitVersion()
      assert.equal(await helperPath.inputValue(),process.env.TVSP_FFMPEG)
      await submit('input[type=submit]')
      await page.reload()
      await waitVersion()
      assert.equal(await helperPath.inputValue(),process.env.TVSP_FFMPEG)
      await helperPath.fill('not-ffmpeg.exe')
      await submit('input[type=submit]')
      assert.match(await page.innerText('body'),/full local path/)
      await page.goto(sys+'playback')
      await waitVersion()
      assert.equal(await helperPath.inputValue(),process.env.TVSP_FFMPEG)
      await helperPath.fill('')
      await submit('input[type=submit]')
      await waitVersion()
      assert.equal(await helperPath.inputValue(),'')
      console.log('FFmpeg discovery, picker, version, invalid save and reset passed')
      await page.goto(epg+'16')
      while(await page.locator('#safeRows tr').count())await page.locator('#safeRows [data-do=remove]').first().click()
      await page.locator('#outputRows [data-delete]').first().click()
      await page.click('#safeAdd')
      await page.selectOption('#safeRows .inputKind','file')
      await page.check('[name=directFile]')
      for(const [button,choice] of [['[data-pick=""]',xmlSource],['[data-pick=folder]',selected]]){
        if(!await page.isVisible('#safeRows .filePath input'))await page.click('#safeRows .sourceEditor summary')
        await page.click('#safeRows '+button)
        await page.getByText('Save configuration to apply.',{exact:true}).waitFor()
        assert.equal(await page.inputValue('#safeRows .filePath input'),choice)
        await submit('#safeEdit input[type=submit]')
        assert.ok(await page.locator('#safeRows').isVisible(),(await page.innerText('body')).slice(0,500))
        await page.reload()
        assert.equal(await page.inputValue('#safeRows .filePath input'),choice)
        assert.ok(await page.isChecked('[name=directFile]'))
      }
      await page.click('#safeRows .sourceEditor summary')
      await capture('XmltvSource')
      const pathBox=await page.locator('#safeRows .filePath input').boundingBox()
      assert.ok(pathBox.width>400,JSON.stringify(pathBox))
      for(const button of await page.locator('#safeRows [data-pick]').all()){
        const box=await button.boundingBox()
        assert.ok(box.x>=pathBox.x+pathBox.width-1 && Math.abs(box.y-pathBox.y)<10,JSON.stringify(box))
      }
      await page.fill('#safeRows .filePath input',path.join(selected,'not-yet-downloaded.xml'))
      await submit('#safeEdit input[type=submit]')
      console.log('XMLTV tray file and folder selection and persistence passed')
    } finally {tray.kill()}
    await page.goto(sys+'08')
    await page.fill('input[name=name]','Preview task')
    await submit('input[value="Add Task"]')
    await page.fill('input[name=command]','PreviewJob')
    assert.ok(await page.locator('input[value="Update Task"]').evaluate(b=>
      Math.abs(b.getBoundingClientRect().right-document.querySelector('input[name=command]').getBoundingClientRect().right)<2))
    await submit('input[value="Update Task"]')
    assert.match(await page.innerText('body'),/PreviewJob/)
    fs.writeFileSync(path.join(data,'commands.json'),JSON.stringify({PreviewJob:{File:path.join(process.env.SystemRoot,'System32','hostname.exe'),Arguments:[]}}))
    await page.goto(sys+'22&name=Preview%20task')
    await page.check('input[name=enabled]')
    await page.fill('input[name=delay]','0')
    await submit('input[value="Update Task"]')
    page.once('dialog',d=>d.accept())
    await submit('a[href*="action=run"]')
    for(let n=0;n<40&&!fs.existsSync(path.join(data,'tasks-history.json'));n++)await wait(250)
    const history=JSON.parse(fs.readFileSync(path.join(data,'tasks-history.json'),'utf8'))
    assert.equal(history[0].Output.trim().toLowerCase(),process.env.COMPUTERNAME.toLowerCase())
    console.log('Approved executable and archived stdout passed')
    const fileView=base+'/servlet/FileManagementDataRes'
    const recent=path.join(selected,'Z newer (Quiz).ts'), prior=path.join(selected,'A older.ts')
    const eventStop=new AbortController()
    try {
      const events=await fetch(base+'/api/pvr/v1/recordings/events',{headers:{'X-TVSP':key},signal:eventStop.signal})
      assert.equal(events.status,200)
      const reader=events.body.getReader()
      const decoder=new TextDecoder()
      let pending=''
      async function notification(expected='recordings'){
        while(!pending.includes('\n')){
          const {value,done}=await reader.read()
          assert.equal(done,false)
          pending+=decoder.decode(value,{stream:true})
        }
        const split=pending.indexOf('\n'),line=pending.slice(0,split)
        pending=pending.slice(split+1)
        assert.equal(line,expected)
      }
      await notification()
      await notification('timers')
      fs.writeFileSync(prior,'older')
      fs.utimesSync(prior,1000000000,1000000000)
      fs.writeFileSync(path.join(selected,'A older.nfo'),'<episodedetails><title>Older</title><showtitle>Older</showtitle><studio>ABC TV</studio><runtime>60</runtime></episodedetails>')
      fs.writeFileSync(recent,'recording')
      const deadline=Date.now()+20000
      const timeout=setTimeout(()=>eventStop.abort(),20000)
      try {
        do {
          await notification()
          const recordings=await readJson('api/pvr/v1/recordings')
          if(recordings.some(x=>x.title==='Older'&&x.duration===3600))break
          assert.ok(Date.now()<deadline,'No pushed recording metadata change')
        }while(true)
      }finally{clearTimeout(timeout)}
      console.log('Authenticated recording notification pushed after filesystem changes')
    }finally{eventStop.abort()}
    await page.goto(fileView)
    await page.locator('a').filter({hasText:'Test & Video'}).click()
    const names=()=>page.locator('td.separator:first-child').allTextContents()
    assert.deepEqual(await names(),[path.basename(recent),path.basename(prior)])
    const iconLink=img=>img==='play'?'button[data-play]':'a:has(img[src="/images/'+img+'.png"])'
    for(const icon of ['delete','RunTask','play'])assert.equal(await page.locator(iconLink(icon)).count(),2)
    assert.equal(await page.innerText('nav a.sel'),'Recordings')
    assert.deepEqual(await page.locator('.recordingTable thead th').allTextContents(),['File Name','Channel','Duration','Size','Actions'])
    const localRecordingHeader=await page.locator('.recordingTable thead').evaluate(el=>el.outerHTML)
    assert.equal(await page.locator('.recordingChannel').filter({hasText:'ABC TV'}).count(),1)
    assert.equal(await page.locator('.recordingDuration').filter({hasText:'1h 0m'}).count(),1)
    const timing=(await page.request.get(page.url())).headers()['server-timing']
    assert.match(timing,/catalogue;dur=/)
    assert.match(timing,/metadata;dur=0\.0(?:,|$)/)
    assert.match(timing,/fileopen;dur=0\.0(?:,|$)/)
    assert.doesNotMatch(timing,/desc="refresh/)
    for(const metric of ['enumeration','directories','eligibility','fileopen','artwork'])assert.ok(timing.includes(metric+';dur='),metric)
    assert.match(timing,/recordings;dur=/)
    const recordLogos=page.locator('#recordingsHeading .channelLogoButton')
    await recordLogos.click()
    await page.locator('.recordingChannel img.channelBadge').waitFor({timeout:5000})
    assert.equal(await recordLogos.textContent(),'Hide Logos')
    await recordLogos.click()
    assert.equal(await page.locator('.recordingChannel img.channelBadge').count(),0)
    await capture('Recordings')
    await page.selectOption('nav select','modern')
    await page.mouse.move(1,1)
    const fileRows=page.locator('.recordingTable tbody tr:has(.recordingActions)')
    const shades=await fileRows.evaluateAll(rows=>rows.map(row=>getComputedStyle(row).backgroundColor))
    assert.equal(shades.length,2)
    assert.notEqual(shades[0],shades[1])
    const controls=await fileRows.first().locator('.recordingActions img').evaluateAll(images=>images.map(img=>{
      const r=img.getBoundingClientRect()
      return {alt:img.alt,centre:r.y+r.height/2,content:getComputedStyle(img).content}
    }))
    assert.deepEqual(controls.map(c=>c.alt),['Delete recording','Run Task','Play Now'])
    assert.equal(new Set(controls.map(c=>c.content)).size,3)
    assert.ok(controls.every(c=>Math.abs(c.centre-controls[0].centre)<1))
    await capture('ModernRecordings')
    await page.selectOption('nav select','')
    const playButton=page.locator('button[data-play]').first()
    const playURL=new URL(await playButton.getAttribute('data-play'),base)
    assert.equal((await page.request.get(playURL.href)).status(),405)
    const desktop=spawn(path.resolve('Windows/dist/TVSchedulerPro.exe'),['--tray'],
      {env:{...process.env,TVSP_TEST_PLAY:'1'},stdio:['ignore','pipe','inherit']})
    try {
      let output=''
      desktop.stdout.on('data',b=>{output+=b.toString()})
      for(let n=0;n<60&&!output.includes('Tray connected')&&desktop.exitCode===null;n++)await wait(200)
      assert.match(output,/Tray connected/)
      fs.appendFileSync(recent,' grows')
      const before=page.url()
      const [response]=await Promise.all([page.waitForResponse(r=>r.url()===playURL.href),playButton.click()])
      assert.equal(response.status(),204)
      assert.equal(response.request().method(),'POST')
      for(let n=0;n<30&&!output.includes(recent);n++)await wait(100)
      assert.ok(output.includes('Play recording: '+recent))
      assert.equal(page.url(),before)
      const outside=new URL(playURL)
      outside.searchParams.set('file',path.join(data,'access.txt'))
      assert.equal((await page.request.post(outside.href,{headers:{Origin:base}})).status(),404)
    } finally {desktop.kill()}
    await page.reload()
    await page.locator(iconLink('RunTask')).first().click()
    await page.getByText('Preview task',{exact:true}).waitFor()
    await page.getByText('Back To Files').click()
    await page.locator(iconLink('RunTask')).first().click()
    page.once('dialog',d=>d.accept())
    await submit('a[href*="action=task"]')
    const ranOnFile=()=>JSON.parse(fs.readFileSync(path.join(data,'tasks-history.json'),'utf8')).some(t=>t.Target===recent && t.Status==='Finished, result 0')
    for(let n=0;n<40&&!ranOnFile();n++)await wait(250)
    assert.ok(ranOnFile())
    for(const [sort,firstName] of [['oldest',prior],['za',recent],['az',prior]]){
      await Promise.all([page.waitForURL(u=>u.searchParams.get('sort')===sort),page.selectOption('select[name=sort]',sort)])
      assert.equal((await names())[0],path.basename(firstName))
    }
    await page.goto(fileView+'?path='+encodeURIComponent(selected))
    assert.equal(await page.inputValue('select[name=sort]'),'az')
    const deletion=await page.locator(iconLink('delete')).first().evaluate(a=>a.href)
    assert.equal((await page.request.get(deletion)).status(),405)
    fs.appendFileSync(prior,'changed')
    assert.equal((await page.request.post(deletion,{headers:{Origin:base}})).status(),404)
    assert.ok(fs.existsSync(prior))
    await page.reload()
    page.once('dialog',d=>d.accept())
    await submit('a[href*="action=01"]:has(img[src="/images/delete.png"]) >> nth=0')
    assert.deepEqual(await names(),[path.basename(recent)])
    assert.ok(!fs.existsSync(prior) && fs.existsSync(recent))
    console.log('Legacy recording actions, desktop playback, snapshot checks and sort selector passed')
    // Leave Recordings before the API fixture triggers catalogue events.
    // Its live refresh can otherwise interrupt navigation to keyboard settings.
    await page.goto(sys+'19')
    // The keyboard catalogue intentionally omits files still within the writer grace period.
    fs.utimesSync(recent,1000000100,1000000100)
    const kodiDelete=path.join(selected,'Kodi deletion test.ts')
    fs.writeFileSync(kodiDelete,'disposable')
    fs.utimesSync(kodiDelete,1000000000,1000000000)
    let kodiRow
    for(let n=0;n<80&&!kodiRow;n++){
      const rows=await readJson('api/pvr/v1/recordings')
      kodiRow=rows.find(x=>x.title==='Kodi deletion test')
      if(!kodiRow)await wait(250)
    }
    assert.ok(kodiRow,'PVR catalogue did not discover disposable capture')
    const deleteURL=base+'/api/pvr/v1/recordings/'+kodiRow.id+'?revision='
    assert.equal((await fetch(deleteURL+'0'.repeat(64),{method:'DELETE',headers:{'X-TVSP':key}})).status,409)
    assert.ok(fs.existsSync(kodiDelete))
    assert.equal((await fetch(deleteURL+kodiRow.revision,{method:'DELETE',headers:{'X-TVSP':key}})).status,204)
    assert.ok(!fs.existsSync(kodiDelete))
    assert.ok(!(await readJson('api/pvr/v1/recordings')).some(x=>x.id===kodiRow.id))
    console.log('Kodi recording deletion and stale revision rejection passed')
    assert.equal(await page.locator('[name=epg_theme]').count(),0)
    assert.doesNotMatch(await page.innerText('main'),/Default EPG Theme/)
    assert.deepEqual(await keyboardTheme.locator('option').allTextContents(),['Classic','Estuary'])
    await keyboardTheme.selectOption('estuary')
    await submit('input[type=submit]')
    assert.equal(await keyboardTheme.inputValue(),'estuary')
    await page.goto(base+'/servlet/ApplyTransformRes?xml=null&xsl=kb-root')
    await page.locator('.estuaryHome #item_0:focus').waitFor({timeout:6000})
    const abcLogo=page.locator('.station img[alt="ABC TV"]')
    await abcLogo.waitFor({timeout:5000})
    assert.equal(await abcLogo.evaluate(el=>getComputedStyle(el).objectFit),'contain')
    assert.ok(await page.locator('.station span').filter({hasText:/^Seven$/}).count())
    for(const channel of ['Unlisted','../ABC TV']){
      assert.equal((await page.request.get(base+'/servlet/ChannelLogo?channel='+encodeURIComponent(channel))).status(),404)
    }
    await page.goto(sys+'19')
    assert.equal(await page.inputValue('#logoFolder'),logoDir)
    await page.fill('#logoFolder','')
    await submit('input[type=submit]')
    await page.goto(base+'/servlet/ApplyTransformRes?xml=null&xsl=kb-root')
    assert.equal(await page.locator('.station [data-logo]').count(),0)
    assert.ok(await page.locator('.estuaryBrand span').evaluate(i=>getComputedStyle(i).backgroundImage.includes('/images/tvsp.svg')))
    const menu=base+'/servlet/ApplyTransformRes?xml=root&xsl=kb-buttons'
    const enter=async()=>Promise.all([page.waitForNavigation(),page.keyboard.press('Enter')])
    await capture('EstuaryHome')
    const tile=page.locator('.station[href*="action=05"]').first()
    const programmeLink=new URL(await tile.getAttribute('href'),base)
    assert.equal(programmeLink.searchParams.get('from'),'home')
    await tile.click()
    await page.getByText('Home',{exact:true}).first().waitFor()
    assert.equal((await page.innerText('#item_0')).trim(),'Home')
    await enter()
    await page.locator('.estuaryHome #item_0:focus').waitFor()
    programmeLink.searchParams.delete('from')
    await page.goto(programmeLink.href)
    assert.equal((await page.innerText('#item_0')).trim(),'EPG')
    assert.match(await page.getAttribute('#item_0','value'),/action=01.*selected=/)
    await page.goto(menu)
    await page.locator('.estuaryHome #item_0:focus').waitFor()
    await page.keyboard.press('ArrowRight')
    assert.equal(await page.locator('.station:focus').count(),1)
    await page.keyboard.press('ArrowLeft')
    assert.equal(await page.locator('#item_0:focus').count(),1)
    await Promise.all([page.waitForNavigation(),page.keyboard.press('Enter')])
    assert.equal(await page.locator('link[href="/css/estuary.css"]').count(),1)
    await page.keyboard.press('ArrowDown')
    await Promise.all([page.waitForNavigation(),page.keyboard.press('Enter')])
    await page.locator('.epgTable').first().waitFor()
    // Inspect the real form payload without saving a schedule or changing a rule.
    const keyboardPayload=async()=>{
      await page.evaluate(()=>{
        document.forms.namedItem('data').submit=function(){
          window.testPayload=Object.fromEntries(new FormData(this))
        }
      })
      await page.keyboard.press('Enter')
      return page.evaluate(()=>window.testPayload)
    }
    const testKeyboardForms=async theme=>{
      const recordings=base+'/servlet/KBFileManagerRes?start=0&show=60'
      const response=await page.goto(recordings)
      const metrics=response.headers()['server-timing']
      assert.match(metrics,/catalogue;dur=[0-9.]+;desc="hit/)
      for(const metric of ['metadata','fileopen','enumeration','artwork'])
        assert.ok(metrics.includes(metric+';dur=0.0'),metrics)
      assert.match(metrics,/recordings;dur=/)
      assert.equal(await page.locator('link[href="/css/estuary.css"]').count(),theme==='Estuary'?1:0)
      await page.getByText(path.basename(recent),{exact:true}).waitFor()
      assert.equal(await page.getByText(path.basename(prior),{exact:true}).count(),0)
      const firstPage=await page.request.get(base+'/servlet/KBFileManagerRes?show=1')
      assert.equal(((await firstPage.text()).match(/action=(?:info|folder)&amp;/g)||[]).length,1)
      console.log(theme+' keyboard Recordings '+metrics)

      const press=key=>page.keyboard.press(key)
      for(const search of [true,false]){
        await page.goto(base+'/servlet/'+(search?'KBEpgItemsRes?action=03':'KBScheduleDataRes?action=02'))
        assert.equal(await page.locator('link[href="/css/estuary.css"]').count(),theme==='Estuary'?1:0)
        await press(search?'ArrowDown':'ArrowUp')
        assert.equal(await page.locator('#name.FormInputSelected').count(),1)
        const original=await page.textContent('#name')
        await press('Enter')
        await press('Enter')
        assert.equal(await page.textContent('#keyboardtext'),'1')
        await press('Escape')
        assert.equal(await page.textContent('#name'),original)
        await press('Enter')
        await press('Enter')
        for(let row=0;row<4;row++)await press('ArrowDown')
        await press('ArrowRight')
        await press('Enter')
        assert.equal(await page.textContent('#name'),'1')
        assert.equal(await page.locator((search?'#type':'#name')+'.FormInputSelected').count(),1)
        if(search){
          await press('ArrowRight')
          const result=await keyboardPayload()
          assert.equal(result.name,'1')
          assert.equal(result.type,'Title')
          assert.equal(result.chan,'Any')
        }else{
          for(let i=0;i<7;i++)await press('ArrowDown')
          await press('ArrowRight')
          const result=await keyboardPayload()
          assert.equal(result.name,'1')
          assert.equal(result.autoDel,'1')
          assert.equal(result.captype,'-1')
          assert.equal(result.capPath,'-1')
        }
      }
      await page.goto(base+'/servlet/KBEpgDataRes?action=03')
      assert.equal((await page.innerText('#item_0.ActiveButton')).trim(),'Cancel')
      await press('ArrowDown')
      assert.match(await page.getAttribute('#item_1.ActiveButton','value'),/^post:/)
      await press('ArrowUp')
      await enter()
      assert.equal(new URL(page.url()).searchParams.get('xml'),'sys-settings')
      console.log(theme+' keyboard editing, form submission and confirmation navigation passed')
    }
    const checkGuideEdges=async edge=>{
      const layout=await page.evaluate(()=>{
        const rect=selector=>document.querySelector(selector).getBoundingClientRect()
        return [rect('.epgHeader').top,innerHeight-rect('.epgFooter').bottom,rect('.epgTableTimes').top]
      })
      assert.deepEqual(layout,[edge,edge,edge+24])
    }
    await checkGuideEdges(0)
    await capture('EstuaryGuide')
    await testKeyboardForms('Estuary')
    await page.goto(sys+'19')
    await keyboardTheme.selectOption('calvi')
    await submit('input[type=submit]')
    assert.equal(await keyboardTheme.inputValue(),'calvi')
    // Exercise mapping creation without pinning the Edge test session to Classic.
    await page.fill('input[name=agent]','TVSP-Test-Agent')
    await submit('form:has(input[name=agent]) input[type=submit]')
    await page.getByText('Remove',{exact:true}).first().waitFor()
    await capture('Themes')
    await page.goto(sys+'45')
    assert.equal(await page.locator('form').count(),3)
    assert.equal(await page.locator('input[type=file]').count(),2)
    assert.equal(await page.locator('form[name=settings] input[type=file]').getAttribute('accept'),'.zip')
    assert.equal(await page.locator('form[name=legacyImport] input[type=file]').getAttribute('accept'),'.sof')
    assert.match(await page.innerText('body'),/Times\.sof.*CaptureDevices\.sof/s)
    await page.locator('form[name=legacyImport] input[type=file]').setInputFiles({name:'Times.sof',mimeType:'application/octet-stream',buffer:Buffer.from('invalid')})
    await Promise.all([page.waitForNavigation(),page.getByRole('button',{name:'Import SOF'}).click()])
    assert.doesNotMatch(await page.innerText('body'),/Added \d+ timers/)
    await page.goto(sys+'45')
    await capture('Settings')
    await page.getByRole('button',{name:'Load Now'}).scrollIntoViewIfNeeded()
    await capture('LoadSettings')
    await page.goto(epg+'02')
    assert.match(await page.innerText('body'),/EPG Data Report/)
    assert.equal(await page.locator('svg[width="600"][height="20"]').count(),5)
    const chart=await page.request.get(base+'/servlet/ContinuityImageDataRes?action=1&channel=ABC%20TV')
    assert.match(await chart.text(),/<svg/)
    await page.goto(sys+'45')
    assert.equal(await page.getByText('System Setup Data (includes email settings)',{exact:true}).count(),2)
    await page.goto(sys+'41')
    const mailFields={'email.server.address':'current.example.test','email.server.port':'587','email.auth.user':'account@example.test','email.from':'sender@example.test','email.to':'recipient@example.test'}
    for(const [name,value] of Object.entries(mailFields))await page.fill('input[name="'+name+'"]',value)
    await page.selectOption('select[name="email.security"]','1')
    await page.check('input[name="email.auth.enabled"]')
    await page.check('input[name="email.send.capfinished"]')
    await page.fill('input[name="email.auth.password"]','dummy-credential')
    await submit('form:has(input[name="email.to"]) input[type=submit]')
    const mailOptions=()=>JSON.parse(fs.readFileSync(path.join(data,'schedule.json'),'utf8')).Options
    const protectedMail=mailOptions()['email.auth.password']
    assert.ok(protectedMail && protectedMail!=='dummy-credential')
    await page.goto(sys+'45')
    const zip=path.join(data,'backup.zip')
    const download=page.waitForEvent('download')
    await page.click('form[name=saveForm] input[type=submit]')
    await (await download).saveAs(zip)
    await page.goto(sys+'41')
    await page.fill('input[name="email.server.address"]','changed.example.test')
    await page.uncheck('input[name="email.send.capfinished"]')
    await submit('form:has(input[name="email.to"]) input[type=submit]')
    assert.equal(mailOptions()['email.auth.password'],'')
    await page.goto(sys+'45')
    await page.setInputFiles('input[name=file]',zip)
    await page.evaluate(()=>document.querySelectorAll('form[name=settings] input[type=checkbox]').forEach(x=>x.checked=x.name==='SystemProp'))
    await submit('form[name=settings] input[type=submit]')
    assert.match(await page.innerText('body'),/SystemProp loaded/)
    await page.goto(sys+'19')
    assert.equal(await keyboardTheme.inputValue(),'calvi')
    assert.equal(await page.locator('[name=epg_theme]').count(),0)
    await page.goto(epg+'12&scrollto=-1')
    await page.locator('.epgProgram').first().waitFor({state:'attached'})
    assert.ok(await page.locator('link[href*="category.css"]').count())
    await page.goto(base+'/servlet/ScheduleDataRes')
    await page.getByText('Evening programme',{exact:true}).waitFor()
    await page.goto(sys+'41')
    for(const [name,value] of Object.entries(mailFields))assert.equal(await page.inputValue('input[name="'+name+'"]'),value)
    assert.equal(await page.inputValue('select[name="email.security"]'),'1')
    assert.ok(await page.isChecked('input[name="email.auth.enabled"]'))
    assert.ok(await page.isChecked('input[name="email.send.capfinished"]'))
    assert.ok(mailOptions()['email.auth.password']===protectedMail)
    assert.equal(await page.inputValue('input[name="email.auth.password"]'),'')
    console.log('SMTP profile, notification flags and protected credential ZIP round trip passed')
    console.log('Editable settings, theme mapping and selective ZIP restore passed')
    await page.goto(base+'/servlet/EpgDataRes?action=22&search=yes&kwMatch=News')
    await page.locator('td.epgSearchResults').first().waitFor()
    await capture('Search')
    const kb=base+'/servlet/KB'
    await page.goto(base+'/servlet/ApplyTransformRes?xml=null&xsl=kb-root')
    assert.equal(page.frames().length,1)
    await page.locator('#item_0').waitFor()
    await page.keyboard.press('ArrowDown')
    await page.keyboard.press('Enter')
    await page.locator('[value*="KBScheduleDataRes"][value*="filter=1"]').first().waitFor()
    await capture('KeyboardSchedules')
    await testKeyboardForms('Classic')
    const destinations=['KBEpgDataRes','KBScheduleDataRes','KBEpgItemsRes','KBScheduleDataRes','KBAutoAddRes','KBFileManagerRes','ApplyTransformRes']
    for(const [i,destination] of destinations.entries()){
      console.log('Testing keyboard menu',i,destination)
      await page.goto(menu)
      for(let n=0;n<i;n++)await page.keyboard.press('ArrowDown')
      await enter()
      assert.equal(new URL(page.url()).pathname,'/servlet/'+destination)
      // An event-driven recordings refresh can replace the document after Enter.
      await page.locator('link[href*="/themes/calvi/"]').first().waitFor({state:'attached'})
      if(i===0){
        await page.keyboard.press('ArrowDown')
        await enter()
        await page.locator('.epgTable').first().waitFor()
        await checkGuideEdges(4)
        await capture('KeyboardGuide')
      }
      if(i===2){
        await page.keyboard.press('ArrowDown')
        await page.keyboard.press('ArrowDown')
        await enter()
        await page.locator('[value*="KBEpgDataRes?action=05"]').first().waitFor()
        await page.keyboard.press('ArrowDown')
        await enter()
        await page.locator('[value*="KBEpgDataRes?action=auto"]').first().waitFor()
        await capture('KeyboardProgramme')
      }
      if(i===3){
        await enter()
        await page.locator('#channel').waitFor()
        await capture('KeyboardManual')
      }
      if(i===6){
        await page.keyboard.press('ArrowDown')
        await enter()
        assert.ok(page.url().startsWith(kb+'SysInfoRes'))
        assert.match(await page.innerText('body'),/Computer/)
      }
    }
    await page.goto(menu)
    for(let round=0;round<20;round++){
      for(let n=0;n<[1,4,5,0][round%4];n++) await page.keyboard.press('ArrowDown')
      await enter()
      assert.equal(new URL(page.url()).pathname,'/servlet/'+destinations[[1,4,5,0][round%4]])
      if(round%4===0){
        await page.goBack()
        await page.goForward()
      }
      await Promise.all([page.waitForNavigation(),page.keyboard.press('Escape')])
      assert.equal(page.url(),menu)
      assert.equal(page.frames().length,1)
      await page.locator('#item_0').waitFor()
    }
    console.log('Keyboard menu, 20 round trips, back/forward, EPG, calendar and system screens passed')
    await page.goto(base+'/settings.html')
    const scanLink='a[href="/servlet/EpgAutoAddDataRes?action=15"]'
    const prompts=[]
    const handleDialog=async dialog=>{
      prompts.push(dialog.message())
      if(prompts.length===2) await dialog.accept()
      else await dialog.dismiss()
    }
    page.on('dialog',handleDialog)
    await page.click(scanLink)
    assert.equal(page.url(),base+'/settings.html')
    await submit(scanLink)
    assert.equal(prompts.length,2)
    assert.match(prompts[0],/Auto-Add Scan/)
    page.off('dialog',handleDialog)
    assert.match(page.url(),/ScheduleDataRes[?]scan=/)
    assert.match(await page.innerText('body'),/Matched and added 0 items from the EPG data/)
    await page.reload()
    assert.match(await page.innerText('body'),/Total matched: 0/)
    await capture('AutoAddResults')
    const auto=base+'/servlet/EpgAutoAddDataRes?action=01'
    const remove='a[href*="action=delete&index="]'
    const title='Test & delete'
    await seed('rules',JSON.stringify({channel:'ABC TV',title,before:5,after:10}))
    for(const theme of ['estuary','calvi']){
      await page.goto(sys+'19')
      await keyboardTheme.selectOption(theme)
      await submit('input[type=submit]')
      await page.goto(kb+'AutoAddRes?action=05&index=0')
      assert.equal(await page.locator('link[href="/css/estuary.css"]').count(),theme==='estuary'?1:0)
      await page.keyboard.press('ArrowRight')
      for(let i=0;i<3;i++)await page.keyboard.press('ArrowDown')
      const before=await page.textContent('#autoDel')
      await page.keyboard.press('ArrowRight')
      const rule=await keyboardPayload()
      assert.equal(rule.startbuffer,'6')
      assert.equal(rule.autoDel,before==='True'?'False':'True')
      assert.equal(rule.index,'0')
      console.log(theme+' keyboard auto-add form passed')
    }
    // Create the match list through the UI before choosing it on the rule.
    await page.goto(base+'/servlet/EpgAutoAddDataRes?action=05')
    await page.fill('input[name=name]','Another show')
    await submit('.matchAdd button[type=submit]')
    await page.goto(auto)
    assert.equal(await page.locator('.legacyBar button.helpIcon + a.primary').innerText(),'Add New')
    await page.mouse.move(0,0)
    const autoHelp=page.locator('.legacyBar button.helpIcon')
    await autoHelp.hover()
    assert.deepEqual(await autoHelp.evaluate(b=>[getComputedStyle(b).backgroundColor,getComputedStyle(b).boxShadow]),['rgba(0, 0, 0, 0)','none'])
    await page.click('a[href*="action=03&index=0"]')
    const additional=page.locator('.matchChoices input[type=checkbox][value="Another show"]')
    assert.equal(await additional.isChecked(),false)
    await additional.check()
    await page.selectOption('select[name=checkType]','2')
    await submit('input[type=submit]')
    assert.equal(page.url(),auto)
    await page.click('a[href*="action=03&index=0"]')
    assert.equal(await additional.isChecked(),true)
    assert.equal(await page.locator('select[name=checkType]').inputValue(),'2')
    await page.goto(auto)
    const widths=await page.locator('tr.autoRule').first().evaluate(row=>Array.from(row.cells,c=>c.offsetWidth))
    assert.ok(widths[0]<=110&&widths[1]>widths[2]&&widths[2]<=260,JSON.stringify(widths))
    assert.equal(await page.locator('select[name=move]').inputValue(),'0')
    assert.equal(await page.locator('img[src="/images/tick.png"]').count(),1)
    await page.goto(base+'/servlet/EpgAutoAddDataRes?action=05')
    const matchRow=page.locator('tr').filter({has:page.getByText('Another show',{exact:true})}).last()
    assert.equal(await matchRow.locator('td').first().innerText(),'1')
    await matchRow.locator('img[src="/images/search.png"]').click()
    assert.match(await page.innerText('body'),/Your quick search for \(Another show\)/)
    await page.goBack()
    await matchRow.locator('a[href*="action=08"]').click()
    assert.equal(await page.locator('input[type=checkbox]:checked').count(),7)
    await page.fill('input[name=searchText]','Example*')
    await submit('form:has([name=searchText]) input[type=submit]')
    await page.fill('[name=span_from_hour]','12')
    await page.fill('[name=span_to_hour]','24')
    await submit('form:has([name=span_to_hour]) input[type=submit]')
    assert.match(await page.innerText('body'),/12:00 to 24:00 Type 0/)
    await page.selectOption('[name=flagValue]','0')
    await submit('form:has([name=flagValue]) input[type=submit]')
    assert.match(await page.innerText('body'),/Repeat = FALSE/)
    await capture('MatchEditor')
    await page.goto(base+'/servlet/FileManagementDataRes')
    assert.match(await page.innerText('body'),/Capture Paths/)
    await page.goto(base+'/servlet/EpgAutoAddDataRes?action=08&name=Another%20show')
    assert.match(await page.innerText('body'),/Example\*/)
    await page.goto(auto)
    console.log('Rule editing, multiple lists and text matching form passed')
    const url=await page.locator(remove).evaluate(a=>a.href)
    assert.equal((await page.request.get(url)).status(),405)
    prompts.length=0
    page.on('dialog',handleDialog)
    await page.click(remove)
    assert.equal(page.url(),auto)
    assert.equal(prompts.length,1)
    assert.ok(prompts[0].includes(title))
    await page.reload()
    assert.equal(await page.locator(remove).count(),1)
    await submit(remove)
    page.off('dialog',handleDialog)
    assert.equal(prompts.length,2)
    assert.equal(page.url(),auto)
    assert.equal(await page.locator(remove).count(),0)
    console.log('Auto-Add deletion: read-only GET, cancel and single confirmation passed')
    console.log('Single confirmation, cancellation and Auto-Add results passed')
    await page.goto(base+'/servlet/ScheduleDataRes')
    const logLink=await page.locator('a[href*="ScheduleDataRes?action=07&"]').first().getAttribute('href')
    const logs=await page.request.get(base+logLink.replace('action=07','action=15'))
    assert.equal(logs.headers()['content-type'],'application/zip')
    assert.equal((await logs.body()).subarray(0,2).toString(),'PK')
    const delSchedule='a[href*="ScheduleDataRes?action=04&"]'
    prompts.length=0
    page.on('dialog',handleDialog)
    await page.click(delSchedule)
    assert.equal(prompts.length,1)
    await submit(delSchedule)
    page.off('dialog',handleDialog)
    assert.equal(prompts.length,2)
    assert.equal(await page.locator(delSchedule).count(),0)
    console.log('Schedule deletion confirmation passed')
    const programmeUrl=epg+'06&id='+(start+7200000)+'&channel=ABC%20TV'
    const [popup]=await Promise.all([page.waitForEvent('popup'),
      page.evaluate(url=>{window.open(url,'popup','width=500,height=450')},programmeUrl)])
    popup.setDefaultTimeout(10000)
    const info=popup.locator('body.programmeDetails > table')
    await popup.locator('a[href*="action=37&"]').click()
    await popup.getByRole('link',{name:'Back',exact:true}).click()
    await info.waitFor()
    assert.equal(popup.url(),programmeUrl)
    await info.hover()
    assert.ok(await info.evaluate(e=>[e,...e.querySelectorAll('td')].every(cell=>getComputedStyle(cell).backgroundColor==='rgb(255, 255, 255)')))
    popup.once('dialog',d=>d.accept())
    await popup.locator('a[href*="action=add&"]').click()
    await popup.locator('.scheduletable .itemdata').first().waitFor()
    await popup.setViewportSize({width:500,height:450})
    assert.ok(await popup.evaluate(()=>document.scrollingElement.scrollWidth<=innerWidth))
    await popup.screenshot({path:path.join(out,'SchedulePopup.png'),fullPage:true})
    popup.once('dialog',d=>d.accept())
    await popup.locator(delSchedule).first().click()
    await popup.getByText('No Schedule Items',{exact:true}).waitFor()
    await popup.close()
    console.log('Guide add and narrow schedule popup passed')

    const batchFile=path.join(selected,'xmltv.xml')
    fs.copyFileSync(path.resolve('Windows/examples/update-windows.bat'),path.join(selected,'update-windows.bat'))
    const update=()=>spawnSync('cmd.exe',['/d','/c','update-windows.bat','/noemail'],{cwd:selected,encoding:'utf8',timeout:30000})
    assert.equal(update().status,1)
    await seed('rules',JSON.stringify({channel:'ABC TV',title:'Batch show',before:5,after:10,enabled:true}))
    fs.writeFileSync(batchFile,'<tv><channel id="0"><display-name>ABC TV</display-name></channel>'+
      '<programme channel="0" start="'+stamp(start+7200000)+'" stop="'+stamp(start+9000000)+'"><title>Batch show</title></programme></tv>')
    await page.goto(epg+'16')
    await page.click('#safeRows .sourceEditor summary')
    await page.fill('#safeRows .filePath input',batchFile)
    const afterLoad='select[name="guide.source.schedule.posttask"]'
    await page.selectOption(afterLoad,'Preview task')
    const taskRuns=()=>JSON.parse(fs.readFileSync(path.join(data,'tasks-history.json'),'utf8')).length
    const initialRuns=taskRuns()
    await submit('#safeEdit input[type=submit]')
    await Promise.all([page.waitForNavigation(),page.click('#safeRows [data-do=run]')])
    assert.match(await page.innerText('body'),/Local XMLTV file/)
    assert.equal(await page.inputValue('select[name=source]'),await page.locator('select[name=source] option').first().getAttribute('value'))
    console.log('Single-source local preview passed')
    assert.equal(taskRuns(),initialRuns)
    const result=update()
    for(let n=0;n<40&&taskRuns()===initialRuns;n++)await wait(250)
    assert.equal(taskRuns(),initialRuns+1)
    console.log('After loading ran once after reload and skipped preview')
    assert.equal(result.status,0,result.stdout+result.stderr)
    assert.match(result.stdout,/1 added, 0 existing/)
    assert.match(update().stdout,/0 added, 1 existing/)
    assert.match(fs.readFileSync(path.join(selected,'logs','update-windows.log'),'utf8'),/1 programmes available/)
    console.log('Windows XMLTV batch reload and rescan passed')
    // Capture the notification on loopback. Never send test mail externally.
    const messages=[]
    const smtp=require('node:net').createServer(socket=>{
      // Windows SmtpClient may reset the loopback socket after DATA is accepted.
      socket.on('error',e=>{if(e.code!=='ECONNRESET'||!messages.length)throw e})
      socket.setEncoding('utf8')
      socket.write('220 localhost ready\r\n')
      let pending='',body=null
      socket.on('data',chunk=>{
        pending+=chunk
        while(pending.includes('\r\n')){
          const i=pending.indexOf('\r\n'),line=pending.slice(0,i)
          pending=pending.slice(i+2)
          if(body!==null){
            if(line!=='.'){body+=line+'\n';continue}
            messages.push(body)
            body=null
          }else if(line==='DATA'){body='';socket.write('354 go ahead\r\n');continue}
          else if(line==='QUIT'){socket.end('221 closing\r\n');return}
          socket.write('250 OK\r\n')
        }
      })
    })
    await new Promise(resolve=>smtp.listen(0,'127.0.0.1',resolve))
    try {
      await page.goto(sys+'41')
      await page.fill('input[name="email.server.address"]','127.0.0.1')
      await page.fill('input[name="email.server.port"]',String(smtp.address().port))
      await page.uncheck('input[name="email.auth.enabled"]')
      await page.selectOption('select[name="email.security"]','0')
      await page.check('input[name="email.send.xmltv"]')
      await submit('form:has(input[name="email.to"]) input[type=submit]')
      assert.ok(await page.isChecked('input[name="email.send.xmltv"]'))
      await page.goto(epg+'16')
      await page.check('input[name="guide.watch"]')
      await submit('#safeEdit input[type=submit]')
      assert.ok(await page.isChecked('input[name="guide.watch"]'))
      const replacement=fs.readFileSync(batchFile,'utf8').replace('Batch show','Auto update')
      fs.writeFileSync(batchFile+'.part',replacement)
      fs.renameSync(batchFile+'.part',batchFile)
      for(let n=0;n<150&&!messages.length;n++)await wait(500)
      assert.equal(messages.length,1)
      assert.match(messages[0],/EPG Update Report/)
      assert.equal((await readJson('guide?q=Auto')).shows[0].title,'Auto update')
      console.log('Watched XMLTV replacement and SMTP report passed')
    } finally {smtp.close()}
    await page.goto(epg+'16')
    assert.equal(await page.inputValue(afterLoad),'Preview task')
    await page.click('#safeRows [data-do=toggle]')
    await submit('#safeEdit input[type=submit]')
    await page.click('#safeRows td:nth-child(4) summary')
    await page.getByText('Edit channel map',{exact:true}).click()
    assert.match(await page.innerText('#feedMap'),/ABC TV/)
    await page.fill('[name=target0]','ABC TV')
    await page.fill('[name=minutes0]','5')
    await submit('#feedMap button[type=submit]')
    assert.equal(await page.inputValue('[name=minutes0]'),'5')
    await capture('DisabledLocalMap')
    await page.goto(epg+'16')
    assert.ok(await page.locator('#safeRows [data-do=run]').isDisabled())
    assert.ok(await page.locator('#safeRows [aria-label=Enable]').isVisible())
    console.log('Disabled local channel mapping saved without enabling the source')


    await page.goto(sys+'02')
    await page.selectOption('select[name="security.authentication"]','1')
    await page.locator('input[name="security.captcha"]').check()
    await page.fill('input[name="security.username"]','test')
    await page.fill('input[name="security.password"]','temporary-test')
    await submit('input[type=submit]')
    await page.fill('#key',key)
    await page.fill('#user','test')
    await page.fill('#password','temporary-test')
    await page.click('#login input[type=submit]')
    const numbers=(await page.innerText('#check')).match(/\d+/g).map(Number)
    // Exercise template challenges only after the disposable service owns its data directory.
    for(const [url,action] of [[sys+'02','03'],[sys+'playback','playback'],[sys+'45','39'],[sys+'22&name=Preview%20task','23'],
                               [base+'/servlet/ChannelDataRes?action=12','import']]){
      const fields=await page.evaluate(async ({url,action})=>{
        const response=await fetch(url)
        const doc=new DOMParser().parseFromString(await response.text(),'text/html')
        const form=Array.from(doc.forms).find(f=>
          (f.elements.namedItem('action')?.value || new URL(f.getAttribute('action'),url).searchParams.get('action'))===action)
        return [response.status,form?.querySelectorAll('input[name=answer][required]').length,
          !!form?.querySelector('input[type=hidden][name=challenge]')?.value,!!doc.querySelector('[name=sessionID],#SecurityImage')]
      },{url,action})
      assert.deepEqual(fields,[200,1,true,false],url)
    }
    await page.fill('input[name=answer]',String(numbers[0]+numbers[1]))
    await page.locator('input[name="security.captcha"]').uncheck()
    await submit('input[type=submit]')
    assert.equal(await page.locator('input[name="security.captcha"]').isChecked(),false)
    // Use the runner's own address as the only permitted client. No trust store edits.
    await page.goto(sys+'network')
    await page.check('#lan')
    const localIp=await page.locator('input[name=address]').first().inputValue()
    await page.locator('input[name=address]').first().check()
    const notedRules=['# Test clients = notes only','',localIp+' = RRR # Runner <test> # LAN']
    await page.fill('#webRules',notedRules.join('\n'))
    await page.fill('#httpsPort','18443')
    await submit('.networkAccess button[type=submit]')
    await page.locator('.certInfo').waitFor()
    assert.equal(await page.inputValue('#webRules'),notedRules.join('\n'))
    const publicUrl=sys+'network&download=certificate'
    const der=await (await page.request.get(publicUrl)).body()
    const cert=new (require('node:crypto').X509Certificate)(der)
    assert.deepEqual(der,cert.raw)
    assert.equal(cert.checkIP(localIp),localIp)
    const machine=process.env.COMPUTERNAME.toLowerCase()
    assert.ok(cert.checkHost(machine))
    assert.equal(cert.ca,false)
    await submit('.networkAccess button[type=submit]')
    assert.deepEqual(await (await page.request.get(publicUrl)).body(),der)
    await capture('AutomaticCertificate')
    // Unmanaged recording created outside TVSP; old enough to be completed.
    const remoteLegacy=path.join(selected,'Remote legacy.ts')
    fs.writeFileSync(remoteLegacy,'remote fixture')
    fs.utimesSync(remoteLegacy,1000000000,1000000000)
    fs.writeFileSync(path.join(selected,'Remote legacy.nfo'),'<episodedetails><title>Remote legacy</title><studio>ABC TV</studio><runtime>60</runtime></episodedetails>')
    const remoteSortFixture=path.join(selected,'Z remote sort.ts')
    fs.writeFileSync(remoteSortFixture,'sort fixture')
    fs.utimesSync(remoteSortFixture,1000000100,1000000100)
    const playableFixture=path.join(selected,'Remote playback sample.ts')
    fs.copyFileSync(path.resolve('Windows/checks/fixtures/remote-playback.ts'),playableFixture)
    fs.utimesSync(playableFixture,1000000200,1000000200)
    const damagedFixture=path.join(selected,'Remote damaged playback sample.ts')
    const originalTs=fs.readFileSync(playableFixture)
    const rawMap=Buffer.from('02b0170001c10000e100f0001be100f0000fe101f0002f44b99b','hex')
    fs.writeFileSync(damagedFixture,Buffer.concat([originalTs.subarray(0,8192),rawMap,rawMap,originalTs.subarray(8192)]))
    fs.utimesSync(damagedFixture,1000000300,1000000300)
    const exited=new Promise(resolve=>service.once('exit',resolve))
    service.kill()
    await exited
    service=spawn(path.resolve('Windows/dist/TVSchedulerPro.exe'),[],{stdio:'inherit'})
    for(let i=0;i<60;i++){
      if(service.exitCode!==null)throw Error('HTTPS service failed to start')
      if(await fetch(base).then(r=>r.ok).catch(()=>false))break
      await wait(500)
    }
    const secure=(route,host=localIp,override)=>new Promise((resolve,reject)=>{
      require('node:https').get('https://'+host+':18443'+route,{
        ca:cert.toString(),agent:false,family:4,
        lookup:(_name,_options,done)=>done(null,localIp,4),
        // Keep TLS authenticated to the recorder while testing the HTTP Host check.
        servername:override?machine:undefined,
        headers:override?{Host:override}:{}
      },res=>{
        res.resume()
        resolve(res.statusCode)
      }).on('error',reject)
    })
    assert.equal(await secure('/'),200)
    assert.equal(await secure('/',machine),200)
    assert.equal(await secure('/',machine,'other.invalid:18443'),403)
    assert.equal(await secure('/servlet/SystemDataRes?action=network',machine),403)
    const remotePage=(route,method='GET',extraHeaders={})=>new Promise((resolve,reject)=>{
      require('node:https').request('https://'+localIp+':18443'+route,{
        method,ca:cert.toString(),agent:false,family:4,
        headers:{'X-TVSP':key,'X-TVSP-User':'test','X-TVSP-Password':'temporary-test',...(method==='POST'?{Origin:'https://'+localIp+':18443'}:{}),...extraHeaders}
      },res=>{
        let html=''
        res.setEncoding('utf8')
        res.on('data',chunk=>html+=chunk)
        res.on('end',()=>resolve({status:res.statusCode,html,headers:res.headers}))
      }).on('error',reject).end()
    })
    const recordingsPath='/servlet/RemoteRecordings'
    assert.match((await remotePage('/')).html,/meta name='web-access' content='RRR'/)
    const remoteRows=await remotePage(recordingsPath)
    assert.equal(remoteRows.status,200)
    assert.match(remoteRows.html,/<h1>Recorded Files<\/h1>/)
    assert.match(remoteRows.html,/class="standardTable recordingTable"/)
    assert.ok(remoteRows.html.includes(localRecordingHeader),'Remote and local table headings differ')
    assert.match(remoteRows.html,/action="\/servlet\/RemoteRecordings"/)
    assert.match(remoteRows.html,/<select name="sort"/)
    const tableBody=html=>html.match(/<table class="standardTable recordingTable">.*?<tbody>(.*?)<\/tbody>/s)[1]
    const readTable=tableBody(remoteRows.html)
    const legacyRow=html=>tableBody(html).match(/<tr><td class='separator recordingName'><span[^>]*>Remote legacy\.ts<\/span>.*?<\/tr>/s)?.[0]
    const readRow=legacyRow(remoteRows.html)
    assert.ok(readRow,'Remote view did not list unmanaged recording with metadata')
    assert.match(readRow,/<td class='separator recordingChannel'>ABC TV<\/td>/)
    assert.match(readRow,/<td class='separator recordingDuration'>1h 0m<\/td>/)
    assert.match(readRow,/<td class='separator recordingSize'>[\d,]+ KB<\/td>/)
    assert.match(readRow,/class='recordingActions'/)
    assert.match(readRow,/action=player'[^>]*><img[^>]*alt='Play recording'/)
    assert.match(readRow,/action=download'[^>]*><img[^>]*alt='Download recording'/)
    const remoteId=readRow.match(/\?id=([A-F0-9]{64})&amp;action=player/)[1]
    assert.doesNotMatch(readTable,/action=delete|FileManagementDataRes|[?&](?:amp;)?(?:file|path|stamp)=/)
    assert.doesNotMatch(remoteRows.html,/name=['"]path['"]/)
    assert.ok(!readTable.includes(selected),'Remote table leaked a server filesystem path')
    const sortNames=(html)=>[...tableBody(html).matchAll(/class='separator recordingName'><span[^>]*>([^<]*)<\/span>/g)].map(m=>m[1])
    for(const [sort,legacyFirst] of [['newest',false],['oldest',true],['az',true],['za',false]]){
      const sorted=await remotePage(recordingsPath+'?sort='+sort)
      assert.equal(sorted.status,200)
      assert.match(sorted.html,new RegExp("<option value='"+sort+"' selected>"))
      const names=sortNames(sorted.html),legacy=names.indexOf('Remote legacy.ts'),other=names.indexOf('Z remote sort.ts')
      assert.ok(legacy>=0 && other>=0)
      assert.equal(legacy<other,legacyFirst,sort)
      assert.ok(sorted.headers['set-cookie'].some(c=>c.includes('tvsp-files='+sort)&&/secure/i.test(c)))
    }
    const remembered=await remotePage(recordingsPath,'GET',{Cookie:'tvsp-files=oldest'})
    assert.match(remembered.html,/<option value='oldest' selected>/)
    const invalidSort=await remotePage(recordingsPath+'?sort=invalid')
    assert.match(invalidSort.html,/<option value='newest' selected>/)
    assert.match(remoteRows.headers['server-timing'],/catalogue;dur=/)
    const remoteLink=recordingsPath+'?id='+remoteId+'&action='
    assert.doesNotMatch(readRow,/action=(?:tasks|delete)/)
    assert.equal((await remotePage(remoteLink+'tasks')).status,403)
    assert.equal((await remotePage(remoteLink+'task','POST')).status,403)
    const remotePlayer=await remotePage(remoteLink+'player')
    assert.equal(remotePlayer.status,200)
    assert.match(remotePlayer.headers['content-type'],/text\/html/)
    assert.match(remotePlayer.html,/<video id="remoteVideo" controls playsinline/)
    assert.match(remotePlayer.html,/data-transport="false"/)
    assert.ok(remotePlayer.html.includes('data-source="'+recordingsPath+'?id='+remoteId+'&amp;action=stream"'))
    assert.match(remotePlayer.html,/Try original stream/)
    assert.doesNotMatch(remotePlayer.html,/vendor\/mpegts/)
    const originalPlayer=await remotePage(remoteLink+'player&original=1')
    assert.match(originalPlayer.html,/data-transport="true"/)
    assert.match(originalPlayer.html,/src='\/javascript\/vendor\/mpegts\.js'/)
    assert.match(remotePlayer.html,/src='\/javascript\/remote-playback\.js'/)
    assert.match(remotePlayer.html,/action=download/)
    assert.doesNotMatch(remotePlayer.html,/data-source="[^"]*(?:file=|stamp=|path=)/)
    assert.equal((await remotePage(remoteLink+'player','POST')).status,403)
    assert.equal((await remotePage(recordingsPath+'?action=player&id=invalid')).status,404)
    assert.equal((await remotePage(recordingsPath+'?action=stream&id=invalid')).status,404)
    assert.equal((await remotePage(remoteLink+'stream')).status,502)
    const scriptResponse=await remotePage('/javascript/vendor/mpegts.js')
    assert.equal(scriptResponse.status,200)
    assert.equal(require('node:crypto').createHash('sha256').update(scriptResponse.html).digest('hex'),
      '4a02ce6b7fc1f83bf2e10e0950ee34e36fd7a718717427c5f800269a90ce6895')
    // Authenticate in a real remote browser and check FFmpeg playback from clean and damaged TS.
    // The certificate/host checks above use the real CA; only browser trust is bypassed.
    const remoteBrowser=await browser.newPage({ignoreHTTPSErrors:true})
    try {
      const origin='https://'+localIp+':18443'
      const downloads=[]
      remoteBrowser.on('download',d=>downloads.push(d))
      // A fragment-only transition would leave the sign-in document on screen.
      const destination=origin+recordingsPath+'?from=login%20test'
      await remoteBrowser.goto(destination+'#recordings')
      await remoteBrowser.fill('#key',key)
      await remoteBrowser.fill('#user','test')
      await remoteBrowser.fill('#password','temporary-test')
      await remoteBrowser.click('#login input[type=submit]')
      await remoteBrowser.waitForURL(destination)
      assert.equal(await remoteBrowser.evaluate(()=>performance.getEntriesByType('navigation')[0].type),'navigate')
      assert.ok((await remoteBrowser.context().cookies(destination)).some(c=>
        c.name==='tvsp-session'&&c.secure&&c.httpOnly&&c.sameSite==='Strict'))
      const modes=['stream','stream&compatible=1']
      for(const filename of ['Remote playback sample.ts','Remote damaged playback sample.ts']){
        const playableRow=remoteBrowser.locator('.recordingTable tbody tr').filter({hasText:filename})
        await playableRow.waitFor()
        const playerLink=await playableRow.locator('a:has(img[alt="Play recording"])').getAttribute('href')
        assert.match(playerLink,/action=player$/)
        const mode=modes.shift()
        const mediaResponse=remoteBrowser.waitForResponse(r=>r.url().endsWith('&action='+mode))
        if(mode==='stream') await playableRow.locator('a:has(img[alt="Play recording"])').click()
        else await remoteBrowser.goto(origin+playerLink+'&compatible=1')
        await remoteBrowser.locator('#remoteVideo').waitFor()
        const video=remoteBrowser.locator('#remoteVideo')
        await video.evaluate(v=>{v.muted=true;v.play().catch(()=>{})})
        const streamed=await mediaResponse
        assert.equal(streamed.status(),200)
        assert.equal(streamed.headers()['content-type'],'video/mp4')
        assert.equal(streamed.headers()['accept-ranges'],'none')
        const mp4=(await remotePage(playerLink.replace(/action=player$/,'action='+mode))).html
        for(const tag of ['ftyp','moof','avc1','mp4a']) assert.ok(mp4.includes(tag),tag)
        await remoteBrowser.waitForFunction(()=> {
          const v=document.getElementById('remoteVideo')
          return v?.videoWidth===160 && v.currentTime>0.2
        },null,{timeout:20000})
        assert.equal(downloads.length,0,'Play triggered a file download')
        assert.ok(remoteBrowser.url().includes('&action=player'))
        if(filename==='Remote playback sample.ts')await remoteBrowser.goto(origin+recordingsPath)
      }
      // A failed stream shows the explicit download fallback and does not navigate.
      await remoteBrowser.route('**/servlet/RemoteRecordings?*',route=>{
        const u=new URL(route.request().url())
        return u.searchParams.get('action')==='stream'?route.fulfill({status:404,body:''}):route.continue()
      })
      await remoteBrowser.reload()
      await remoteBrowser.locator('#playbackStatus').filter({hasText:'Use Download recording'}).waitFor({timeout:20000})
      assert.equal(downloads.length,0)
      assert.equal(await remoteBrowser.getByRole('link',{name:'Download recording'}).count(),1)
    } finally {await remoteBrowser.close()}
    const remoteDownload=await remotePage(remoteLink+'download')
    assert.equal(remoteDownload.status,200)
    assert.equal(remoteDownload.html,'remote fixture')
    assert.match(remoteDownload.headers['content-disposition'],/attachment/)
    const remotePlay=await remotePage(remoteLink+'play','GET',{Range:'bytes=0-5'})
    assert.equal(remotePlay.status,206)
    assert.equal(remotePlay.html,'remote')
    assert.equal(remotePlay.headers['content-disposition'],undefined)
    assert.match(remotePlay.headers['content-type'],/video\/mp2t/)
    assert.equal((await remotePage(remoteLink+'delete','POST')).status,403)
    assert.ok(fs.existsSync(remoteLegacy))
    assert.equal((await remotePage(recordingsPath+'?action=delete&id=invalid','POST')).status,403)
    assert.equal((await remotePage('/servlet/FileManagementDataRes')).status,403)
    const summary=await remotePage('/settings.html')
    assert.equal(summary.status,200)
    assert.match(summary.html,/Settings · Read only/)
    assert.doesNotMatch(summary.html,/<form|temporary-test|webRules/)
    assert.equal((await remotePage('/servlet/SystemDataRes?action=02')).status,403)
    assert.equal((await remotePage('/state')).status,403)
    assert.equal((await remotePage('/servlet/ScheduleDataRes?action=01')).status,403)
    assert.equal((await remotePage('/servlet/EpgDataRes?action=16')).status,403)
    assert.equal((await remotePage('/servlet/EpgDataRes?action=add','POST')).status,403)
    assert.equal((await remotePage('/servlet/EpgAutoAddDataRes?action=15','POST')).status,403)
    assert.equal((await remotePage('/servlet/ScheduleDataRes?action=04','POST')).status,403)
    assert.equal((await remotePage('/servlet/EpgDataRes?action=22')).status,200)
    assert.doesNotMatch((await remotePage('/servlet/ScheduleDataRes')).html,/Add New|Archive and retention/)
    console.log('Verified read-only schedules and recordings, denied edits and settings')
    console.log('Verified machine-name HTTPS and rejected unknown Host and remote settings')
    assert.equal(await secure('/servlet/SystemDataRes?action=network'),403)
    console.log('Automatic certificate download, reuse and verified HTTPS after restart passed')
    // Exercise the same authenticated peer as an administrator after a policy change.
    const stopped=new Promise(resolve=>service.once('exit',resolve))
    service.kill()
    await stopped
    const listenerPath=path.join(data,'listener.json')
    const policy=JSON.parse(fs.readFileSync(listenerPath,'utf8'))
    assert.equal(Object.hasOwn(policy,'Clients'),false)
    assert.deepEqual(policy.WebRules,notedRules)
    const subnet=localIp.split('.').slice(0,3).join('.')+'.*'
    policy.WebRules=[localIp+' = W,W,W # Administrator',subnet+' = RRR # Other clients']
    fs.writeFileSync(listenerPath,JSON.stringify(policy))
    service=spawn(path.resolve('Windows/dist/TVSchedulerPro.exe'),[],{stdio:'inherit'})
    for(let i=0;i<60;i++){
      if(service.exitCode!==null)throw Error('Admin HTTPS service failed to start')
      if(await fetch(base).then(r=>r.ok).catch(()=>false))break
      await wait(500)
    }
    const adminSettings=await remotePage('/settings.html')
    assert.equal(adminSettings.status,200)
    for(const method of ['GET','POST'])assert.equal((await remotePage('/servlet/SystemDataRes?action=playback',method)).status,403)
    assert.equal((await remotePage('/ffmpeg-file','POST')).status,403)
    assert.equal((await remotePage('/ffmpeg-version','POST')).status,403)
    assert.doesNotMatch((await remotePage('/servlet/SystemDataRes?action=02')).html,/ffmpegPath|browseFFmpeg/)
    assert.equal((await remotePage('/state')).status,200)
    assert.match(adminSettings.html,/meta name='web-access' content='WWW'/)
    const networkHtml=(await remotePage('/servlet/SystemDataRes?action=network')).html
    assert.match(networkHtml,/id="webRules"/)
    assert.doesNotMatch(networkHtml,/manageFirewall|firewallSubnet|firewallStatus/)
    assert.match((await remotePage('/servlet/EpgDataRes?action=16')).html,/id="safeEdit"/)
    assert.match((await remotePage('/servlet/ScheduleDataRes')).html,/Add New/)
    assert.equal((await remotePage('/servlet/SystemDataRes?action=network','POST')).status,403)
    assert.equal((await remotePage('/api/pvr/v1/channels')).status,403)
    assert.equal((await remotePage('/launch')).status,403)
    const adminRows=await remotePage(recordingsPath)
    assert.equal(adminRows.status,200)
    const adminRow=legacyRow(adminRows.html)
    assert.ok(adminRow)
    assert.match(adminRow,/data-item='Remote legacy\.ts'[^>]*href='[^']+action=delete'[^>]*><img[^>]*alt='Delete recording'/)
    assert.match(adminRow,/action=player'/)
    assert.match(adminRow,/action=download'/)
    assert.match(adminRow,/action=delete'.*action=tasks'.*alt='Run Task'.*action=player'.*action=download'/s)
    assert.doesNotMatch(adminRow,/FileManagementDataRes|[?&](?:amp;)?(?:file|path|stamp)=/)
    const adminId=adminRow.match(/\?id=([A-F0-9]{64})&amp;action=delete/)[1]
    assert.equal((await remotePage(recordingsPath+'?id='+adminId+'&action=player','POST')).status,405)
    const taskBase=recordingsPath+'?id='+adminId+'&action='
    const choices=await remotePage(taskBase+'tasks')
    assert.equal(choices.status,200)
    assert.doesNotMatch(choices.html,/PreviewJob|FileManagementDataRes\?|[?&](?:amp;)?(?:file|path|stamp)=/)
    assert.ok(!choices.html.includes(remoteLegacy))
    const token=choices.html.match(/action=task&amp;task=([A-F0-9]{64})'>Preview task<\/a>/)[1]
    const runTask=taskBase+'task&task='+token
    assert.equal((await remotePage(runTask)).status,405)
    assert.equal((await remotePage(runTask+'0','POST')).status,404)
    assert.ok([302,303].includes((await remotePage(runTask,'POST')).status))
    const completed=()=>JSON.parse(fs.readFileSync(path.join(data,'tasks-history.json'),'utf8'))
      .some(t=>t.Name==='Preview task' && t.Target===remoteLegacy && t.Status==='Finished, result 0')
    for(let n=0;n<40&&!completed();n++)await wait(250)
    assert.ok(completed(),'Remote task did not finish on the selected recording')
    const adminDelete=recordingsPath+'?id='+adminId+'&action=delete'
    assert.equal((await remotePage(adminDelete)).status,405)
    assert.ok(fs.existsSync(remoteLegacy))
    const remoteDeleted=await remotePage(adminDelete,'POST')
    assert.ok([302,303].includes(remoteDeleted.status),'Remote deletion did not redirect: '+remoteDeleted.status)
    assert.ok(!fs.existsSync(remoteLegacy))
    assert.equal((await remotePage(runTask,'POST')).status,404)
    assert.equal((await remotePage(recordingsPath+'?id='+adminId+'&action=stream')).status,404)
    assert.equal((await remotePage(recordingsPath+'?id='+adminId+'&action=play')).status,404)
    assert.equal((await remotePage(recordingsPath+'?id='+adminId+'&action=player')).status,404)
    console.log('Remote legacy recording catalogue, ranged playback, download and permission-controlled deletion passed')
    console.log('Verified full web settings, network origin checks and local-only endpoints')
    assert.deepEqual(errors,[])
    console.log('Classic UI smoke test passed')
  } finally {
    if(browser) await browser.close()
    service.kill()
  }
}
verify().catch(e=>{console.error(e);process.exitCode=1})
