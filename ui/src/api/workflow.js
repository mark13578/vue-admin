import request from '@/utils/request'

export function listDefinition(query) { return request({ url: '/wf/definition/list', method: 'get', params: query }) }
export function getDefinition(id) { return request({ url: '/wf/definition/' + id, method: 'get' }) }
export function saveDefinition(data) { return request({ url: '/wf/definition', method: 'post', data }) }
export function publishDefinition(id) { return request({ url: `/wf/definition/${id}/publish`, method: 'post' }) }
export function delDefinition(id) { return request({ url: '/wf/definition/' + id, method: 'delete' }) }
export function validateGraph(graph) { return request({ url: '/wf/definition/validate', method: 'post', data: graph }) }
export function exportDefinition(id) { return request({ url: `/wf/definition/${id}/export`, method: 'get' }) }
export function previewApprovers(data) { return request({ url: '/wf/definition/preview-approvers', method: 'post', data }) }

export function startable() { return request({ url: '/wf/startable', method: 'get' }) }
export function startInstance(data) { return request({ url: '/wf/instance', method: 'post', data }) }
export function actTask(id, data) { return request({ url: `/wf/task/${id}/act`, method: 'post', data }) }
export function withdrawInstance(id, comment) { return request({ url: `/wf/instance/${id}/withdraw`, method: 'post', data: { comment } }) }
export function resumeInstance(id, assignTo) { return request({ url: `/wf/instance/${id}/resume`, method: 'post', data: { assignTo } }) }
export function listTodo(query) { return request({ url: '/wf/todo', method: 'get', params: query }) }
export function listDone(query) { return request({ url: '/wf/done', method: 'get', params: query }) }
export function listMine(query) { return request({ url: '/wf/instance/mine', method: 'get', params: query }) }
export function listInstances(query) { return request({ url: '/wf/instance/list', method: 'get', params: query }) }
export function getInstance(id) { return request({ url: '/wf/instance/' + id, method: 'get' }) }
export function createDefaultNotifications() { return request({ url: '/wf/definition/default-notifications', method: 'post' }) }

export function reassignTasks(data) { return request({ url: '/wf/task/reassign', method: 'post', data }) }
export function openTaskCount(userId) { return request({ url: '/wf/task/count/' + userId, method: 'get' }) }
export function myDelegations() { return request({ url: '/wf/delegation/mine', method: 'get' }) }
export function saveDelegation(data) { return request({ url: '/wf/delegation', method: 'post', data }) }
export function delDelegation(id) { return request({ url: '/wf/delegation/' + id, method: 'delete' }) }
export function myPhrases() { return request({ url: '/wf/phrase/mine', method: 'get' }) }
export function savePhrases(phrases) { return request({ url: '/wf/phrase/mine', method: 'put', data: { phrases } }) }
export function mySignature() { return request({ url: '/wf/signature/mine', method: 'get' }) }
export function saveSignature(image) { return request({ url: '/wf/signature/mine', method: 'put', data: { image } }) }
export function wfReport(params) { return request({ url: '/wf/report', method: 'get', params }) }
