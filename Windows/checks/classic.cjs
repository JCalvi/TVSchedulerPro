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
      const r=await fetch(base+'/'+route,{method:'POST',headers:{'X-TVSP':key},body})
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
    await page.goto(base+'/servlet/EpgDataRes?action=22&search=yes&kwMatch=News')
    await page.locator('td.epgSearchResults').first().waitFor()
    await capture('Search')
    assert.deepEqual(errors,[])
    console.log('Classic UI smoke test passed')
  } finally {
    if(browser) await browser.close()
    service.kill()
  }
}
verify().catch(e=>{console.error(e);process.exitCode=1})
