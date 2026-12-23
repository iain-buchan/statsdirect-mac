await until(()=>innerWidth<=900,'minimum width');
click('total');click('fit');
await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
check(document.documentElement.scrollWidth===innerWidth && document.querySelector('main').scrollWidth<=innerWidth,'No horizontal overflow at the minimum window size');
for(const selector of ['header','.library','.bar','.arrows','.tabs']) {
 const box=document.querySelector(selector);check(box.scrollWidth<=box.clientWidth+1,'Controls fit at minimum width · '+selector);
}
