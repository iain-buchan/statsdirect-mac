// The Swift console test supplies actual requests from RunRecordR.read.
import {pathToFileURL} from 'node:url';
const grid = pathToFileURL(process.cwd() + '/Grid/');
const {WorkbookStore} = await import(new URL('workbook.mjs',grid));
const {columnValues} = await import(new URL('analysis-source.mjs',grid));
const {tutorInfo} = await import(new URL('tutor-data.mjs',grid));
const {sheet,requests} = JSON.parse(process.argv[2]);
const w = new WorkbookStore();
w.load({name:'Synthetic.xlsx',sheets:[sheet]});
try {
  console.log(JSON.stringify(requests ? {results:requests.map(r=>columnValues(w,0,r))} : tutorInfo(w,0)));
} catch (error) {
  console.log(JSON.stringify({error:error.message}));
}
