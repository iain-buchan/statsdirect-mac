import React, {useRef,useState} from 'react';

type Difference = {cell:string,previous:string|null,local:string,held:boolean,carried?:boolean};
type Calculator = {
  state:{generation:number,errors:number},
  opening:number, w:{revision:number}, review:{differences:Difference[]},
  accept:(generation:number)=>boolean
};
// The app is told when the results are taken: no edit, and nothing to save, but what it read of the worksheet before is out of date.
export function CalculationReview({calculator,onAccept}:{calculator:Calculator,onAccept:()=>void}) {
  const dialog=useRef<HTMLDialogElement>(null);
  const [start,setStart]=useState(0);
  const {generation,errors}=calculator.state;
  const {differences:items}=calculator.review;
  const page=items.slice(start,start+20);
  return <>
    <button className="review-calculation" onClick={()=>dialog.current?.showModal()}>Review results…</button>
    <dialog ref={dialog} className="worksheet-dialog calculation-review" aria-label="Review formula results">
      <form method="dialog">
        <h2>Review formula results</h2>
        <p>{items.every(item=>item.carried) ? 'These results differed from the values in the file before the workbook was last saved here. That save did not keep the file\'s values, so the question is still open.' :
          'Some saved values differ from StatsDirect\'s own calculation. Either may be wrong.'}</p>
        {calculator.opening!==calculator.w.revision &&
          <p>The comparison below is from opening the file. Edits have since changed the worksheet.</p>}
        {page.length>0 && <>
          <table><thead><tr><th>Cell at open</th><th>Saved</th><th>StatsDirect at open</th></tr></thead>
            <tbody>{page.map(({cell,previous,local,held},i)=>
              <tr key={i}><td>{cell}</td><td>{previous===null?'Not kept':previous||'Empty text'}</td><td>{held?'Unavailable · ':''}{local||'Empty text'}</td></tr>)}</tbody>
          </table>
          {items.length>20 && <div>
            <button type="button" disabled={!start} onClick={()=>setStart(start-20)}>Previous</button>
            {' '+(start+1)+'–'+(start+page.length)+' of '+items.length+' '}
            <button type="button" disabled={start+20>=items.length} onClick={()=>setStart(start+20)}>Next</button>
          </div>}
        </>}
        <p>Use StatsDirect's results for this session only after checking them. You can keep results on hold and check the workbook in Excel.</p>
        {errors>0 && <p>Cells with errors or unsupported formulas remain unavailable.</p>}
        <div className="dialog-actions">
          <button type="submit" autoFocus>Keep on hold</button>
          <button className="use-calculation" type="button" onClick={()=>{if(calculator.accept(generation))onAccept();}}>Use StatsDirect's results</button>
        </div>
      </form>
    </dialog>
  </>;
}
