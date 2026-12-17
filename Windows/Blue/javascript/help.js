document.body.classList.add('helpPage')
try {
  const colour=localStorage.getItem('tvsp-colour')
  if(['dark','blue','modern'].includes(colour))document.body.classList.add(colour)
} catch {}
window.addEventListener('load',()=>{
  if(window.name!=='help_popup')return
  const w=Math.min(screen.availWidth,680+outerWidth-innerWidth)
  const h=Math.min(screen.availHeight,Math.ceil(document.body.getBoundingClientRect().height)+outerHeight-innerHeight+8)
  window.resizeTo(w,h)
  window.moveTo((screen.availLeft||0)+(screen.availWidth-w)/2,(screen.availTop||0)+(screen.availHeight-h)/2)
})
