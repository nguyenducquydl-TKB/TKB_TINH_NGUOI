// UI-only: preserve Tab; prevent scrolling only for grid navigation keys.
document.addEventListener('keydown',e=>{if(e.target.matches('.slot')&&['ArrowLeft','ArrowRight','ArrowUp','ArrowDown','Home','End','Enter',' '].includes(e.key))e.preventDefault();});
