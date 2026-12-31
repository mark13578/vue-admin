import request from '@/utils/request'

export function listDefinition(query) { return request({ url: '/wf/definition/list', method: 'get', params: query }) }
export function getDefinition(id) { return request({ url: '/wf/definition/' + id, method: 'get' }) }
export function saveDefinition(data) { return request({ url: '/wf/definition', method: 'post', data }) }
export function publishDefinition(id) { return request({ url: `/wf/definition/${id}/publish`, method: 'post' }) }
export function delDefinition(id) { return request({ url: '/wf/definition/' + id, method: 'delete' }) }
export function validateGraph(graph) { return request({ url: '/wf/definition/validate', method: 'post', data: graph }) }
export function exportDefinition(id) { return request({ url: `/wf/definition/${id}/export`, method: 'get' }) }
export function previewApprovers(data) { return request({ url: '/wf/definition/preview-approvers', method: 'post', data }) }
