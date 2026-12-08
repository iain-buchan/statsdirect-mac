import React from 'react';
import {groupHeadingMode, groupRangeRoles, rangeAddress} from './grouped-ranges.mjs';
import {sliceData, sliceHeading, sliceHeadingChoices} from './operation-data.mjs';

export function GroupRangeFields({prompt, ranges, change, pick}:{
  prompt:any, ranges:any[], change:(values:any[])=>void, pick:(button:HTMLElement,index?:number)=>void
}) {
  const roles=groupRangeRoles(prompt);
  function update(index:number, fields:object) {
    change(ranges.map((range,i)=>i===index?{...range,...fields}:range));
  }
  return <div className="worksheet-slices">
    <button type="button" onClick={e=>pick(e.currentTarget)}>Select ranges in worksheet…</button>
    {ranges.map((r,i)=>{
      const mode=groupHeadingMode(r.role), heading=sliceHeading(r,mode,r.heading);
      const labels:Record<string,string>={
        sheet:r.sheet ? 'Use worksheet heading · '+r.sheet : 'Keep all selected rows',
        first:'First selected cell is the title · '+r.first,
        nearby:'Use title above the range · '+(r.nearby?.label??''), data:'Count the first cell as data'
      };
      const options=sliceHeadingChoices(r,mode);
      return <fieldset key={i} className="worksheet-slice">
        <legend>{rangeAddress(r)}</legend>
        <label>Use for <select value={r.role??''} onChange={e=>update(i,{role:e.target.value,heading:undefined})}>
          <option value="">Choose role</option>
          {roles.map(role=><option key={role.key} value={role.key}>{role.label}</option>)}
        </select></label>
        {options.length>1&&<label>Column title <select value={heading} onChange={e=>update(i,{heading:e.target.value})}>
          {options.map(key=><option key={key} value={key}>{labels[key]}</option>)}
        </select></label>}
        <span>{sliceData(r,heading).count} data rows</span>
        {r.role&&<button type="button" aria-label={'Change '+rangeAddress(r)} onClick={e=>pick(e.currentTarget,i)}>Change range…</button>}
        <button type="button" aria-label={'Remove '+rangeAddress(r)} onClick={()=>change(ranges.filter((_,j)=>i!==j))}>Remove</button>
      </fieldset>;
    })}
  </div>;
}
