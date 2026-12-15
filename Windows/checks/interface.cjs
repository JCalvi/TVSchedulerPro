const fs=require('fs'), assert=require('assert/strict')
const html=fs.readFileSync(require('path').join(__dirname,'..','index.html'),'utf8')
class Element{
 constructor(){this.children=[];this.value='';this.events={}}
 append(...n){this.children.push(...n)}
 replaceChildren(...n){this.children=n;this.value=n[0]?.value||''}
 addEventListener(name,f){this.events[name]=f}
 querySelectorAll(){return this.children.flatMap(row=>row.children.filter(x=>x.checked))}
 async click(){await this.events.click({preventDefault(){}})}
}
const ids=Object.fromEntries([...html.matchAll(/id="([^"]+)"/g)].map(m=>[m[1],new Element()]))
const nav=new Element()
global.document={getElementById:id=>ids[id],createElement:()=>new Element(),querySelector:()=>nav,querySelectorAll:()=>[]}
global.Option=class{constructor(text,value){this.value=value}}
global.sessionStorage={};global.setInterval=()=>{};global.confirm=()=>true
const show={channel:'ABC',title:'News',description:'News headlines',start:'2030-01-01T10:00:00Z',end:'2030-01-01T10:30:00Z'}
const data={channels:{ABC:{name:'ABC',frequency:226500,programId:21}},mapping:{},jobs:[],tuners:['T1'],rules:[]}
global.fetch=async(url,opts)=>{
 const path=url.split('?')[0], body=opts.body?JSON.parse(opts.body):null
 assert.equal(opts.headers['X-TVSP'],'key')
 if(path==='/record')data.jobs.push({...body,id:1,pending:true,status:'Waiting',start:body.show.start,end:body.show.end})
 if(path==='/cancel/1')data.jobs[0].pending=false
 if(path==='/rules')data.rules.push(body)
 if(path==='/remove-rule')data.rules=[]
 if(path==='/tuners'&&body)assert.deepEqual(body,['T1'])
 return {ok:true,text:()=>JSON.stringify(({'/tuners':{T1:'Device'},'/state':data,'/guide':{shows:[show],ids:['abc.au']}})[path]||{})}
}
eval(html.split('<script>')[1].split('</script>')[0])
;(async()=>{
 for(const [k,v] of Object.entries({key:'key',minutes:30,count:1,title:'Manual',before:2,after:10})) ids[k].value=v
 await ids.connect.click();await ids.now.click()
 assert.equal(data.jobs[0].show.channel,'ABC')
 await ids.jobs.children[0].children[1].onclick()
 assert.equal(data.jobs[0].pending,false)
 await ids.results.children[0].children[2].onclick()
 assert.equal(data.rules.length,1)
 await ids.rules.children[0].children[1].onclick()
 assert.equal(data.rules.length,0)
 await ids.results.children[0].children[1].onclick()
 assert.equal(data.jobs[1].after,10)
 await ids.detect.click();await ids.save.click()
 assert.equal(ids.save.textContent,'Saved')
 assert.equal(ids.notice.textContent,'')
 console.log('PASS: JS with mocked DOM/API - connect, manual recording, cancel, guide rule add/remove, guide timer, tuners')
})().catch(e=>{console.error(e,ids.notice.textContent);process.exitCode=1})
