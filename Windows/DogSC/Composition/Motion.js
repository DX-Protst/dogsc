// Trusted controller for the isolated motion page. It receives only typed field overrides
// and a clip-local timestamp. No path, document data or native objects are exposed.
((edits) => {
    const root = document.documentElement;
    const vars = document.createElement("style");
    vars.textContent = ":where([data-split]>span.dogsc-unit){display:inline-block}html,body{overflow:hidden!important}*::-webkit-scrollbar{display:none}";
    document.head.prepend(vars);

    const fields = Object.create(null);
    const source = document.getElementById("dogsc-params");
    if (source) {
        let values;
        try { values = JSON.parse(source.textContent); } catch { values = {}; }
        for (const [key, value] of Object.entries(values || {}).slice(0,256)) {
            if (!["string","number","boolean"].includes(typeof value) || key.length > 200) continue;
            const update = edits.fields.find(p => p.key === key);
            let actual = value;
            if (update) {
                actual = typeof value === "boolean" ? update.value === "true"
                    : typeof value === "number" ? (+update.value || 0) : update.value;
            }
            fields[key] = actual;
        }
    }
    const rule = vars.sheet.cssRules[vars.sheet.insertRule("*, *::before, *::after, :root {}",vars.sheet.cssRules.length)];
    for (const [name, value] of Object.entries(fields)) {
        const key = "--" + CSS.escape(name);
        root.style.setProperty(key,String(value));
        rule.style.setProperty(key,String(value),"important");
        for (const el of document.querySelectorAll("[data-param]")) {
            if (el.dataset.param === name) el.textContent = String(value);
        }
    }

    function key(el) {
        if (el.id) return "#" + el.id;
        if (el.dataset.param) return "param:" + el.dataset.param;
        if (el.dataset.name) return "name:" + el.dataset.name;
        const path = [];
        for (let n=el; n && n!==document.body; n=n.parentElement) {
            path.unshift(Array.prototype.indexOf.call(n.parentElement.children,n));
        }
        return "path:" + path.join(".");
    }
    function targets() {
        const nodes=[];
        for (const el of document.body.querySelectorAll("*")) {
            if (nodes.length>=511) break;
            if (el.closest(".dogsc-unit") || /^(script|style|link|meta|br|template|noscript)$/i.test(el.tagName)) continue;
            if (el.closest("svg") && el.tagName.toLowerCase()!=="svg") continue;
            const id=key(el);
            if (id.length>512) continue;
            const r=el.getBoundingClientRect(),style=getComputedStyle(el);
            const txt=el.hasAttribute("data-split") || Array.from(el.childNodes).some(n=>n.nodeType===3 && n.textContent.trim());
            const shape=/^(svg|img|canvas|video)$/i.test(el.tagName);
            const painted=style.backgroundColor!=="rgba(0, 0, 0, 0)" || style.backgroundImage!=="none" ||
                style.boxShadow!=="none" || ["Top","Right","Bottom","Left"].some(s=>parseFloat(style["border"+s+"Width"])>0);
            if (style.display==="none" || r.width>=innerWidth*.95&&r.height>=innerHeight*.95) continue;
            if (!txt && !shape && !el.id && !el.dataset.name && !el.dataset.param && !painted) continue;
            nodes.push({el,id,txt});
        }
        return nodes;
    }

    const list=targets();
    const bg=[document.body,...document.body.querySelectorAll(":scope > *, :scope > * > *")].find(el=>{
        const r=el.getBoundingClientRect(),s=getComputedStyle(el);
        return r.width>=innerWidth*.95 && r.height>=innerHeight*.95 &&
            (s.backgroundColor!=="rgba(0, 0, 0, 0)" || s.backgroundImage!=="none");
    }) || document.body;
    list.unshift({el:bg,id:"background",txt:false});
    const patch=new Map(edits.nodes.map(n=>[n.key,n]));
    for (const {el,id,txt} of list) {
        const p=patch.get(id);
        if (!p) continue;
        if (txt && p.text!=null) {
            if(el.hasAttribute("data-split") || !el.children.length)el.textContent=p.text;
            else {
                const own=Array.from(el.childNodes).filter(n=>n.nodeType===3 && n.textContent.trim());
                own.forEach((n,i)=>n.textContent=i===0?p.text:"");
            }
        }
        const set=(k,v)=>el.style.setProperty(k,v,"important");
        if (p.hidden)set("visibility","hidden");
        if (p.color)set("color","#"+p.color);
        if (p.font)set("font-family",JSON.stringify(p.font));
        if (p.bold!=null)set("font-weight",p.bold?"700":"400");
        if (p.fill!=null)set("background",p.fill?"#"+p.fill:"transparent");
        if (p.size!==1)set("scale",String(p.size));
        if (p.angle)set("rotate",p.angle+"deg");
        if (p.x || p.y)set("translate",(p.x*100)+"vw "+(p.y*100)+"vh");
        if (p.opacity!==1)set("opacity",String(p.opacity));
    }
    for (const el of document.querySelectorAll("[data-split]")) {
        const value=el.textContent,svg=el.namespaceURI==="http://www.w3.org/2000/svg";
        const units=el.dataset.split==="words"?value.split(/(\s+)/):
            Array.from(new Intl.Segmenter(undefined,{granularity:"grapheme"}).segment(value),u=>u.segment);
        el.textContent="";let i=0;
        const count=units.filter(a=>a.trim().length).length;
        for (const u of units) {
            if (!u.trim()){el.appendChild(document.createTextNode(u));continue;}
            const span=svg?document.createElementNS(el.namespaceURI,"tspan"):document.createElement("span");
            span.setAttribute("class","dogsc-unit");span.textContent=u;
            span.style.setProperty("--i",i++);span.style.setProperty("--n",count);
            el.appendChild(span);
        }
        el.setAttribute("data-split-done","");
    }
    if (typeof window.dogsc?.params === "function") window.dogsc.params(fields);
    function hex(value) {
        if (!value || value==="transparent" || value==="rgba(0, 0, 0, 0)") return "";
        const nums=value.match(/[\d.]+/g);
        return !nums || nums.length<3 ? "" : nums.slice(0,3).map(n=>Math.min(255,Math.round(+n)).toString(16).padStart(2,"0")).join("").toUpperCase();
    }
    const inspect=()=>({
        fields:Object.entries(fields).map(([key,value])=>({key,value:String(value).slice(0,8192),type:typeof value})),
        nodes:list.map(({el,id,txt})=>{
            const r=el.getBoundingClientRect(),s=getComputedStyle(el);
            const text=txt?el.textContent.trim().slice(0,8192):null;
            const name=id==="background"?"背景":el.dataset.name||el.dataset.param||el.id||text||(/^(img)$/i.test(el.tagName)?"图片":"图形");
            return {key:id,name:name.slice(0,64),text,color:hex(s.color)||"FFFFFF",fill:hex(s.backgroundColor),
                font:s.fontFamily.split(",")[0].replace(/['"]/g,"").slice(0,200),bold:parseInt(s.fontWeight)>=600,
                hidden:s.visibility==="hidden",box:{x:r.left/innerWidth,y:r.top/innerHeight,w:r.width/innerWidth,h:r.height/innerHeight}};
        })
    });
    window.__dogscFrame=async(t,details)=>{
        await document.fonts.ready;
        if(typeof window.dogsc?.seek === "function") await window.dogsc.seek(t);
        for(const anim of document.getAnimations()){anim.pause();anim.currentTime=t*1000;}
        void document.body.offsetWidth;
        return details?inspect():true;
    };
    return true;
})
