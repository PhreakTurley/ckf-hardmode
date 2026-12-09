// The reference page does not load this editor script.
const draft = DATA.draft || {};
const preparedOverrides = DATA.preparedOverrides || {};
const maxRosterWeight = 2147483647;
const rosterScope = ['MonsterGroupId','MonsterType','Slot','Faction','MinSecLevel','MaxSecLevel','Exclusive'];
const rosterKey = row => rosterScope.map(field => row[field]).join(':');
const draftSignature = () => JSON.stringify(Object.entries(draft).sort());
let savedDraft = draftSignature();
let draftRevision = DATA.draftRevision;
let rosterBusy = false;
let sortByIntroduction = false;

function rosterLanes(old, base) {
 const lanes = new Map();
 for (const row of [...old.rows,...base.rows]) {
  const key = rosterKey(row);
  if (!lanes.has(key)) lanes.set(key,{row,key,official:[],source:[],weights:[]});
 }
 for (const row of old.rows) lanes.get(rosterKey(row)).official.push(row);
 for (const row of base.rows) lanes.get(rosterKey(row)).source.push(row);
 for (const lane of lanes.values()) {
  lane.weights = NEW_PLS.map(pl => lane.official.reduce((total,row) => total + (plOK(row,pl) ? row.WeightedRoll : 0), 0));
 }
 return [...lanes.values()];
}

function laneOverride(key, pl) {
 const change = draft[key]?.[pl];
 return change===undefined ? preparedOverrides[key]?.[pl] : change ?? undefined;
}

function effectiveLaneWeight(key, pl, startingWeight) {
 for (let level=pl;level>=NEW_PLS[0];level--) {
  const value=laneOverride(key,level);
  if (value!==undefined) return value;
 }
 return startingWeight;
}

function firstWeightedPL(lane) {
 return NEW_PLS.find(pl => effectiveLaneWeight(lane.key,pl,lane.weights[pl-1])>0) ?? (NEW_PLS.at(-1)+1);
}

function previewRows(old, base) {
 return rosterLanes(old,base).flatMap(lane => {
  const changes = draft[lane.key];
  if (!changes) return lane.source;
  const rows = [];
  for (const pl of NEW_PLS) {
   const weight = effectiveLaneWeight(lane.key,pl,lane.weights[pl-1]);
   if (!weight) continue;
   const last = rows.at(-1);
   if (last && last.MaxPowerLevel === pl && last.WeightedRoll === weight) {
    last.MaxPowerLevel = pl+1;
   } else {
    rows.push({...lane.row,MonsterGroupMemberId:null,MinPowerLevel:pl,MaxPowerLevel:pl+1,WeightedRoll:weight});
   }
  }
  return rows;
 });
}

function assignmentLabel(row) {
 const securityLabel = row.MinSecLevel || row.MaxSecLevel
  ? bandText(row.MinSecLevel,row.MaxSecLevel ? row.MaxSecLevel-1 : Infinity,'Security')
  : 'All security';
 return [row.Faction ? 'Faction only' : 'Shared', securityLabel,
         row.Exclusive ? 'Exclusive '+row.Exclusive : ''].filter(Boolean).join(' · ');
}

function renderWeightEditor() {
 const {old,base} = comparisonContext();
 const lanes = rosterLanes(old,base)
  .filter(({row}) => matches(row.MonsterType) && secOK(row) && (squadSlot==='all' || row.Slot===Number(squadSlot)));
 const basicPG = faction().basicPG;
 const firstPL = new Map(sortByIntroduction ? lanes.map(lane => [lane.key,firstWeightedPL(lane)]) : []);
 lanes.sort((a,b) => a.row.Slot-b.row.Slot ||
  (sortByIntroduction ? firstPL.get(a.key)-firstPL.get(b.key) ||
   Number(b.row.MonsterType===basicPG)-Number(a.row.MonsterType===basicPG) : 0) ||
  DATA.units[a.row.MonsterType].name.localeCompare(DATA.units[b.row.MonsterType].name) ||
  a.key.localeCompare(b.key));
 const levels = comparisonLevels(NEW_PLS);
 const scroll = $('weight-grid');
 const scrollLeft = scroll.scrollLeft;
 const columnCount = levels.length+3;
 let html = '<table aria-describedby="weight-help"><thead><tr><th scope="col">Enemy</th>' +
  '<th scope="col" class="num">HP · PL 5</th><th scope="col" class="num">Armor · PL 5</th>';
 html += levels.map(pl => '<th scope="col" class="cell">PL '+pl+'</th>').join('');
 html += '</tr></thead>';
 for (const slot of new Set(lanes.map(({row}) => row.Slot))) {
  html += '<tbody><tr class="section-row"><th scope="rowgroup" colspan="'+columnCount+'">Slot '+slot+'</th></tr>';
  for (const {row,key,weights} of lanes.filter(lane => lane.row.Slot===slot)) {
   const unit = DATA.units[row.MonsterType];
   const label = assignmentLabel(row);
   html += '<tr><th scope="row">'+esc(unit.name)+'<span class="weapon-class">'+esc(label)+' · PG '+row.MonsterType+'</span></th>' +
    stats(row.MonsterType);
   for (const pl of levels) {
    const value = laneOverride(key,pl);
    const effective = effectiveLaneWeight(key,pl,weights[pl-1]);
    const description = unit.name+', slot '+slot+', '+label+', PL '+pl;
    html += '<td><input class="weight-cell" type="text" inputmode="numeric" autocomplete="off" aria-label="'+esc(description)+
     '" data-assignment="'+key+'" data-pl="'+pl+'" data-base="'+weights[pl-1]+'" placeholder="'+effective+
     '" value="'+(value ?? '')+'"'+(value===undefined?'':' data-edited')+'></td>';
   }
   html += '</tr>';
  }
  html += '</tbody>';
 }
 if (!lanes.length) html += '<tbody><tr><td colspan="'+columnCount+'" class="empty">No assignments match the current filters.</td></tr></tbody>';
 scroll.innerHTML = html+'</table>';
 scroll.scrollLeft=scrollLeft;
 updateRosterActions();
}

function updateRosterActions(message) {
 const invalid = !!$('weight-grid').querySelector('[aria-invalid]');
 const count = Object.values(draft).reduce((n,cells) => n + Object.keys(cells).length, 0);
 const dirty = draftSignature()!==savedDraft || DATA.draftNeedsReview;
 $('save-roster').disabled = rosterBusy || invalid || !dirty || !!DATA.draftError;
 $('export-roster').disabled = rosterBusy || invalid;
 if (message!==undefined) $('weight-feedback').textContent=message;
 else if (invalid) $('weight-feedback').textContent='Enter a whole number from 0 to '+maxRosterWeight.toLocaleString()+'.';
 else $('weight-feedback').textContent=DATA.draftError ||
  (DATA.draftNeedsReview?'The roster baseline changed. Review the retained edits before saving.':
   count?(dirty? count+' changes · Unsaved draft':count+' changes · Saved draft'):dirty?'Unsaved draft':'No draft changes');
}

async function rosterAction(action) {
 rosterBusy=true;
 updateRosterActions(action==='save'?'Saving roster draft…':'Compiling roster SQL…');
 const edits = structuredClone(draft);
 const signature = draftSignature();
 let message;
 try {
  const response = await fetch('/api/rosters/'+action,{
   method:'POST',
   headers:{'Content-Type':'application/json','X-CKF-Token':DATA.token},
   body:JSON.stringify({edits,basis:DATA.basis,draftRevision,draftTarget:DATA.draftTarget})
  });
  const result = await response.json();
  if (!response.ok) throw new Error(result.error);
  if (action==='save') {
   draftRevision=result.draftRevision;
   DATA.draftNeedsReview=false;
   savedDraft=signature;
   message=draftSignature()===signature?'Roster draft saved.':undefined;
  } else {
   const url=URL.createObjectURL(new Blob([result.sql],{type:'application/sql'}));
   const link=document.createElement('a');
   link.href=url;
   link.download='enemy-rosters.sql';
   document.body.appendChild(link);
   link.click();
   link.remove();
   setTimeout(() => URL.revokeObjectURL(url),1000);
   message=result.statements+' SQL statements exported against Official data.';
  }
 } catch(error) {message=error.message;}
 finally {
  rosterBusy=false;
  updateRosterActions(message);
 }
}

function initializeRosterEditor() {
 document.body.classList.add('roster-editing');
 document.querySelector('h1').textContent='Enemy Rosters';
 document.querySelector('header .sub').textContent=DATA.provenance.preparedSql
  ? 'Prepared Enemy Difficulty weights are loaded as editable overrides.'
  : 'Starting weights from Official data.';
 document.querySelector('[data-view="comparison"]').textContent='Edit and compare';
 document.querySelector('[data-view="squads"]').hidden=true;
 document.querySelector('footer').hidden=true;
 if(DATA.comparisonNotice) {
  $('comparison-status').textContent=DATA.comparisonNotice+' Starting weights use Official data.';
  $('comparison-status').hidden=false;
 }
 $('weight-editor').hidden=false;
 $('weight-grid').addEventListener('input',event => {
  const input=event.target;
  if (!input.matches('.weight-cell')) return;
  const {assignment,pl}=input.dataset;
  const raw=input.value.trim();
  const value=Number(raw);
  if (raw && (!/^\d+$/.test(raw) || value>maxRosterWeight)) {
   input.setAttribute('aria-invalid','true');
   updateRosterActions();
   return;
  }
  input.removeAttribute('aria-invalid');
  const prepared = preparedOverrides[assignment]?.[pl];
  const override = raw ? value : undefined;
  if (override===prepared) {
   if (draft[assignment]) {
    delete draft[assignment][pl];
    if (!Object.keys(draft[assignment]).length) delete draft[assignment];
   }
  } else {
   (draft[assignment] ??= {})[pl]=override ?? null;
  }
  input.toggleAttribute('data-edited',override!==undefined);
  for (const cell of input.closest('tr').querySelectorAll('.weight-cell')) {
   cell.placeholder=effectiveLaneWeight(assignment,Number(cell.dataset.pl),Number(cell.dataset.base));
  }
  renderComparison();
  updateRosterActions();
 });
 $('weight-grid').addEventListener('focusout',event => {
  const input=event.target;
  if (!input.matches('.weight-cell')) return;
  input.value=laneOverride(input.dataset.assignment,input.dataset.pl) ?? '';
  input.removeAttribute('aria-invalid');
  updateRosterActions();
 });
 $('sort-roster').addEventListener('click',() => {
  sortByIntroduction = true;
  renderWeightEditor();
 });
 $('save-roster').addEventListener('click',() => rosterAction('save'));
 $('export-roster').addEventListener('click',() => rosterAction('export'));
}
