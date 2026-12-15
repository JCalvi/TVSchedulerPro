// Published Windows service on an ephemeral GitHub runner, using a disposable schedule.
const { chromium } = require('playwright-core')
const { spawn } = require('node:child_process')
const fs = require('node:fs')
const path = require('node:path')
const assert = require('node:assert/strict')
const { setTimeout: wait } = require('node:timers/promises')
const base = 'http://127.0.0.1:8421'
const data = path.join(process.env.ProgramData, 'TV Scheduler Pro Windows')
const out = path.resolve('classic-previews')
const stamp = ms => new Date(ms).toISOString().slice(0,19).replace(/[-T:]/g,'')+' +0000'
async function verify(){
  assert.equal(process.env.GITHUB_ACTIONS,'true')
  assert.equal(fs.existsSync(data),false,'Refusing to overwrite existing data')
  fs.mkdirSync(out,{recursive:true})
  const service = spawn(path.resolve('Windows/dist/TVSchedulerPro.exe'),[],{stdio:'inherit'})
  let browser
  try {
    for(let i=0;i<60;i++){
      if(service.exitCode!==null) throw Error('Service failed to start')
      if(await fetch(base).then(r=>r.ok).catch(()=>false))break
      await wait(500)
    }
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
    browser=await chromium.launch({channel:'msedge',headless:true})
    const page=await browser.newPage({viewport:{width:1440,height:900}})
    page.setDefaultTimeout(10000)
    const errors=[]
    page.on('pageerror',e=>errors.push(e.message))
    page.on('response',r=>{if(r.status()>=400) errors.push(r.status()+' '+r.url())})
    async function capture(name){
      await page.waitForLoadState('load')
      await page.screenshot({path:path.join(out,name+'.png')})
    }
    await page.goto(base)
    await page.locator('#key').fill(key)
    await page.locator('#login input[type=submit]').click()
    await page.getByText('Show EPG',{exact:true}).waitFor()
    assert.equal(await page.locator('body').evaluate(el=>getComputedStyle(el).backgroundColor),'rgb(111, 146, 250)')
    assert.ok(await page.locator('img[src="/images/logo.png"]').evaluate(el=>el.naturalWidth>0))
    await page.getByText('Schedules',{exact:true}).click()
    await page.getByText('Add New',{exact:true}).click()
    await page.locator('td.calendarToday a').click()
    await page.locator('input[name=channel]').first().check()
    await page.fill('#name','Evening programme')
    await page.fill('#duration','60')
    await page.locator('input[name=Submit2]').click()
    await page.getByText('Evening programme',{exact:true}).waitFor()
    await capture('Schedules')
    await page.goto(base)
    await capture('Home')
    await page.getByText('Show EPG',{exact:true}).click()
    await page.locator('.epgProgram').first().waitFor({state:'attached'})
    await capture('Guide')
    await page.goto(base+'/settings.html')
    await capture('System')
    const sys=base+'/servlet/SystemDataRes?action='
    const epg=base+'/servlet/EpgDataRes?action='
    for(const [url,field] of [[sys+'08','name'],[sys+'27','pattern'],[sys+'41','email.to'],[epg+'16','fileDIR'],[sys+'02','schedule.buffer.start'],[sys+'45','file'],[sys+'19','epg_theme']]){
      await page.goto(url)
      assert.ok(await page.locator('[name="'+field+'"]').first().isEnabled(),field)
    }
    const theme=page.locator('select[name=epg_theme]')
    const submit=async selector=>{
      await Promise.all([page.waitForNavigation(),page.locator(selector).first().click()])
    }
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
    const options={'capture.deftype':'0','capture.capturefailedtimeout':'180','schedule.overlap':'1','guide.item.cfmatch.inexact':'1','filebrowser.dirsattop':'0','security.accesslog':'1'}
    for(const [name,value] of Object.entries(options)) await page.selectOption('select[name="'+name+'"]',value)
    await page.fill('input[name="autodel.keepfor"]','17')
    await submit('input[type=submit]')
    await page.reload()
    for(const [name,value] of Object.entries(options)) assert.equal(await page.inputValue('select[name="'+name+'"]'),value)
    assert.equal(await page.inputValue('input[name="autodel.keepfor"]'),'17')
    assert.ok(fs.existsSync(path.join(data,'access.log')))
    await page.goto(sys+'27')
    await page.fill('input[name=pattern]','%n - %c')
    await submit('form[name=newPattern] input[type=submit]')
    assert.match(await page.innerText('body'),/%n - %c/)
    await page.goto(sys+'08')
    await page.fill('input[name=name]','Preview task')
    await submit('input[value="Add Task"]')
    await page.fill('input[name=command]','PreviewJob')
    await submit('input[value="Update Task"]')
    assert.match(await page.innerText('body'),/PreviewJob/)
    await page.goto(sys+'19')
    await theme.selectOption('epg-Horizontal.xsl')
    await submit('input[type=submit]')
    assert.equal(await theme.inputValue(),'epg-Horizontal.xsl')
    await page.fill('input[name=agent]','Windows')
    await submit('form:has(input[name=agent]) input[type=submit]')
    await page.getByText('Remove',{exact:true}).first().waitFor()
    await capture('Themes')
    await page.goto(sys+'45')
    await capture('Settings')
    const zip=path.join(data,'backup.zip')
    const download=page.waitForEvent('download')
    await page.click('form[name=saveForm] input[type=submit]')
    await (await download).saveAs(zip)
    await page.goto(sys+'19')
    await theme.selectOption('epg-Calvi.xsl')
    await submit('input[type=submit]')
    assert.equal(await theme.inputValue(),'epg-Calvi.xsl')
    await page.goto(sys+'45')
    await page.setInputFiles('input[name=file]',zip)
    await page.evaluate(()=>document.querySelectorAll('form[name=settings] input[type=checkbox]').forEach(x=>x.checked=x.name==='SystemProp'))
    await submit('form[name=settings] input[type=submit]')
    assert.match(await page.innerText('body'),/SystemProp loaded/)
    await page.goto(sys+'19')
    assert.equal(await theme.inputValue(),'epg-Horizontal.xsl')
    await page.goto(base+'/servlet/ScheduleDataRes')
    await page.getByText('Evening programme',{exact:true}).waitFor()
    console.log('Editable settings, theme mapping and selective ZIP restore passed')
    await page.goto(base+'/servlet/EpgDataRes?action=22&search=yes&kwMatch=News')
    await page.locator('td.epgSearchResults').first().waitFor()
    await capture('Search')
    const menu=base+'/servlet/ApplyTransformRes?xml=root&xsl=kb-buttons'
    const kb=base+'/servlet/KB'
    await page.goto(base+'/servlet/ApplyTransformRes?xml=null&xsl=kb-root')
    assert.equal(page.frames().length,1)
    await page.locator('#item_0').waitFor()
    await page.keyboard.press('ArrowDown')
    await page.keyboard.press('Enter')
    await page.locator('[value*="KBScheduleDataRes"][value*="filter=1"]').first().waitFor()
    await capture('KeyboardSchedules')
    const destinations=['KBEpgDataRes','KBScheduleDataRes','KBEpgItemsRes','KBScheduleDataRes','KBAutoAddRes','KBFileManagerRes','ApplyTransformRes']
    const enter=async()=>Promise.all([page.waitForNavigation(),page.keyboard.press('Enter')])
    for(const [i,destination] of destinations.entries()){
      console.log('Testing keyboard menu',i,destination)
      await page.goto(menu)
      for(let n=0;n<i;n++)await page.keyboard.press('ArrowDown')
      await enter()
      assert.equal(new URL(page.url()).pathname,'/servlet/'+destination)
      assert.ok(await page.locator('link[href*="/themes/calvi/"]').count(),destination)
      if(i===0){
        await page.keyboard.press('ArrowDown')
        await enter()
        await page.locator('.epgTable').first().waitFor()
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
    await page.goto(auto)
    await page.click('a[href*="action=03&index=0"]')
    await page.fill('textarea[name=additional]','Another show')
    await page.selectOption('select[name=checkType]','2')
    await submit('input[type=submit]')
    assert.equal(page.url(),auto)
    await page.goto(base+'/servlet/EpgAutoAddDataRes?action=criteria&name=Another%20show')
    await page.fill('input[name=term]','Example*')
    await submit('button[value=save]')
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
    await page.goto(sys+'02')
    await page.selectOption('select[name="security.authentication"]','1')
    await page.selectOption('select[name="security.captcha"]','1')
    await page.fill('input[name="security.username"]','test')
    await page.fill('input[name="security.password"]','temporary-test')
    await submit('input[type=submit]')
    await page.fill('#key',key)
    await page.fill('#user','test')
    await page.fill('#password','temporary-test')
    await page.click('#login input[type=submit]')
    const numbers=(await page.innerText('#check')).match(/\d+/g).map(Number)
    await page.fill('input[name=answer]',String(numbers[0]+numbers[1]))
    await page.selectOption('select[name="security.captcha"]','0')
    await submit('input[type=submit]')
    assert.equal(await page.inputValue('select[name="security.captcha"]'),'0')
    assert.deepEqual(errors,[])
    console.log('Classic UI smoke test passed')
  } finally {
    if(browser) await browser.close()
    service.kill()
  }
}
verify().catch(e=>{console.error(e);process.exitCode=1})
