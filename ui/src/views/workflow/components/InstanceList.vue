<template>
  <div class="app-container">
    <el-form :inline="true" @submit.prevent>
      <el-form-item v-if="mode === 'all'" label="關鍵字"><el-input v-model="query.keyword" placeholder="標題或業務編號" clearable style="width: 200px" @keyup.enter="getList" /></el-form-item>
      <el-form-item v-if="mode === 'mine' || mode === 'all'" label="狀態">
        <el-select v-model="query.status" clearable placeholder="全部" style="width: 150px" @change="getList">
          <el-option v-for="(v, k) in INSTANCE_STATUS" :key="k" :label="v.text" :value="k" />
        </el-select>
      </el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="getList">搜尋</el-button><el-button icon="Refresh" @click="getList">重新整理</el-button></el-form-item>
    </el-form>

    <el-table v-loading="loading" :data="rows" @row-dblclick="view">
      <el-table-column label="單號" min-width="110"><template #default="{ row }">{{ row.docNo || row.instanceId }}</template></el-table-column>
      <el-table-column label="標題" prop="title" min-width="200" show-overflow-tooltip />
      <el-table-column label="流程" prop="definitionName" min-width="120" show-overflow-tooltip />
      <el-table-column v-if="mode === 'todo'" label="目前關卡" min-width="120"><template #default="{ row }">{{ row.nodeName }}{{ KIND_TEXT[row.kind] }}</template></el-table-column>
      <el-table-column v-if="mode !== 'mine'" label="起單人" prop="initiator" width="110" />
      <el-table-column v-if="mode === 'done'" label="我的處理" width="110"><template #default="{ row }">{{ TASK_STATUS[row.action] || ACTION_TEXT[row.action] || row.action }}</template></el-table-column>
      <el-table-column v-if="mode === 'done'" label="意見" prop="comment" min-width="140" show-overflow-tooltip />
      <el-table-column v-if="mode !== 'todo'" label="單據狀態" width="150">
        <template #default="{ row }"><el-tag :type="statusTag(row.instanceStatus || row.status).type">{{ statusTag(row.instanceStatus || row.status).text }}</el-tag></template>
      </el-table-column>
      <el-table-column v-if="mode === 'todo'" label="送達時間" width="150"><template #default="{ row }">{{ fmt(row.createTime) }}</template></el-table-column>
      <el-table-column v-if="mode === 'todo'" label="期限" width="150"><template #default="{ row }">{{ fmt(row.dueTime) }}</template></el-table-column>
      <el-table-column v-if="mode === 'done'" label="處理時間" width="150"><template #default="{ row }">{{ fmt(row.finishTime) }}</template></el-table-column>
      <el-table-column v-if="mode === 'mine' || mode === 'all'" label="起單時間" width="150"><template #default="{ row }">{{ fmt(row.startTime) }}</template></el-table-column>
      <el-table-column v-if="mode === 'mine' || mode === 'all'" label="結束時間" width="150"><template #default="{ row }">{{ fmt(row.endTime) }}</template></el-table-column>
      <el-table-column label="操作" width="110" align="center" fixed="right">
        <template #default="{ row }"><el-button link type="primary" :icon="mode === 'todo' ? 'EditPen' : 'View'" @click="view(row)">{{ mode === 'todo' ? '處理' : '查看' }}</el-button></template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="query.pageNum" v-model:limit="query.pageSize" @pagination="getList" />
    <InstanceDetail ref="detail" @changed="getList" />
  </div>
</template>

<script setup>
import { ref, reactive, computed, onMounted } from 'vue'
import { useRoute } from 'vue-router'
import InstanceDetail from './InstanceDetail.vue'
import { INSTANCE_STATUS, TASK_STATUS, ACTION_TEXT, KIND_TEXT, statusTag, fmt } from './wfText'
import { listTodo, listDone, listMine, listInstances } from '@/api/workflow'

const props = defineProps({ mode: { type: String, required: true } })
const rows = ref([]); const total = ref(0); const loading = ref(false); const detail = ref(null)
const query = reactive({ pageNum: 1, pageSize: 10, status: '', keyword: '' })
const api = computed(() => ({ todo: listTodo, done: listDone, mine: listMine, all: listInstances }[props.mode]))

function getList() { loading.value = true; api.value({ ...query, status: query.status || undefined, keyword: query.keyword || undefined }).then(r => { rows.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function view(row) { detail.value.show(row.instanceId) }
getList()

// 通知的連結帶 ?instanceId=，進來就直接開啟該張單
const route = useRoute()
onMounted(() => { const id = route.query.instanceId; if (id) detail.value?.show(Number(id)) })
</script>
