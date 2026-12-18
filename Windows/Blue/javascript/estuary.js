// Native links support Enter, pointer and touch. Arrow keys move actual focus.
(() => {
  const menu = [...document.querySelectorAll('nav a')]
  const grid = document.querySelector('.stations')
  const tiles = [...grid.querySelectorAll('a')]
  // Keep the name visible until the image successfully loads.
  for(const face of grid.querySelectorAll('[data-logo]')){
    const image=new Image()
    image.alt=face.textContent
    image.onload=()=>face.replaceChildren(image)
    image.src=face.dataset.logo
  }
  const clock = document.querySelector('time')
  const formatter = new Intl.DateTimeFormat('en-AU',{hour:'numeric',minute:'2-digit',hour12:true})
  const tick = () => { clock.textContent = formatter.format(new Date()).toUpperCase() }
  tick()
  setInterval(tick,15000)
  for (const link of menu) {
    link.href=link.href.replace(/scshow=(\d+)/,(_,d)=>'show='+Math.max(1,Math.floor((innerHeight-220)/d)))
  }
  let last=0
  function focus(link) {
    if(!link)return
    link.focus({preventScroll:true})
    link.scrollIntoView({block:'nearest',inline:'nearest'})
  }
  document.addEventListener('focusin',e=>{
    const index=menu.indexOf(e.target)
    if(index>=0)last=index
  })
  document.addEventListener('keydown',e=>{
    if(e.altKey||e.ctrlKey||e.metaKey)return
    const key=e.key
    if(e.repeat&&['Enter','Escape','Backspace','Home'].includes(key)){e.preventDefault();return}
    if(!['ArrowDown','ArrowUp','ArrowRight','ArrowLeft','Escape','Home','Backspace'].includes(key))return
    e.preventDefault()
    if(key==='Home')return focus(menu[0])
    if(key==='Escape'||key==='Backspace')return focus(menu[last])
    const n=tiles.indexOf(document.activeElement)
    if(n<0){
      if(key==='ArrowRight')return focus(tiles[0])
      if(key==='ArrowLeft')return
      return focus(menu[(last+(key==='ArrowDown'?1:-1)+menu.length)%menu.length])
    }
    const cols=getComputedStyle(grid).gridTemplateColumns.split(' ').length
    if(key==='ArrowLeft')return focus(n%cols?tiles[n-1]:menu[last])
    if(key==='ArrowRight')return focus((n+1)%cols?tiles[n+1]:null)
    if(key==='ArrowUp')return focus(tiles[n-cols])
    if((Math.floor(n/cols)+1)*cols<tiles.length)focus(tiles[Math.min(tiles.length-1,n+cols)])
  })
  focus(menu[0])
})()
