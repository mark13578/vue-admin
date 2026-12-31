<template>
  <div class="approver-editor">
    <div v-for="(a, i) in model" :key="i" class="row">
      <el-select v-model="a.type" style="width: 150px" @change="reset(a)">
        <el-option v-for="t in APPROVER_TYPES" :key="t.value" :label="t.label" :value="t.value" />
      </el-select>

      <template v-if="a.type === 'deptLeader'">
        <el-select v-model="a.level" style="width: 230px">
          <el-option :value="1" label="申請人所屬部門主管" />
          <el-option v-for="n in 5" :key="n + 1" :value="n + 1" :label="`申請人往上第 ${n + 1} 級部門主管`" />
        </el-select>
      </template>
      <el-select v-else-if="a.type === 'user'" v-model="a.userId" filterable remote clearable :remote-method="search" :loading="loading" placeholder="輸入帳號搜尋" style="width: 230px" @visible-change="v => v && !userOptions.length && search('')">
        <el-option v-for="u in userOptions" :key="u.userId" :label="`${u.nickName}（${u.userName}）`" :value="u.userId" />
      </el-select>
      <el-select v-else-if="a.type === 'role'" v-model="a.roleId" filterable placeholder="選擇角色" style="width: 230px">
        <el-option v-for="r in org.roles" :key="r.roleId" :label="r.roleName" :value="r.roleId" />
      </el-select>
      <el-select v-else-if="a.type === 'post'" v-model="a.postId" filterable placeholder="選擇職務" style="width: 230px">
        <el-option v-for="p in org.posts" :key="p.postId" :label="p.postName" :value="p.postId" />
      </el-select>
      <template v-else-if="a.type === 'deptPost'">
        <el-tree-select v-model="a.deptId" :data="org.depts" node-key="id" :props="{ label: 'label', children: 'children' }" check-strictly default-expand-all placeholder="選擇部門" style="width: 150px" />
        <el-select v-model="a.postId" filterable placeholder="選擇職務" style="width: 150px">
          <el-option v-for="p in org.posts" :key="p.postId" :label="p.postName" :value="p.postId" />
        </el-select>
      </template>
      <el-input v-else-if="a.type === 'field'" v-model="a.field" placeholder="表單欄位名稱，例如 reviewer" style="width: 230px" />
      <span v-else class="hint">單據起單的人</span>

      <el-button link type="danger" icon="Delete" @click="model.splice(i, 1)" />
    </div>
    <el-button link type="primary" icon="Plus" @click="model.push(newApprover())">新增簽核人來源</el-button>
    <div v-if="!model.length" class="hint warn">沒有簽核人，發布時會被擋下。</div>
  </div>
</template>

<script setup>
import { ref, watch, onMounted } from 'vue'
import { APPROVER_TYPES, newApprover } from './graphModel'
import { org, loadOrg, searchUsers, ensureUser, userName } from './org'

const model = defineModel({ type: Array, default: () => [] })
const userOptions = ref([]); const loading = ref(false)

function reset(a) { for (const k of ['userId', 'roleId', 'postId', 'deptId', 'field']) delete a[k]; a.level = 1 }
function search(q) { loading.value = true; searchUsers(q).then(r => { userOptions.value = r }).finally(() => loading.value = false) }

// 已選的人要能顯示名稱
function warm() { for (const a of model.value) if (a.type === 'user' && a.userId && !userOptions.value.some(u => u.userId === a.userId)) ensureUser(a.userId).then(() => { if (!userOptions.value.some(u => u.userId === a.userId)) userOptions.value.push({ userId: a.userId, nickName: userName(a.userId) || '#' + a.userId, userName: a.userId }) }) }
onMounted(() => { loadOrg(); warm() })
watch(() => model.value.length, warm)
</script>

<style scoped>
.row { display: flex; gap: 8px; align-items: center; margin-bottom: 8px; flex-wrap: wrap }
.hint { color: #909399; font-size: 12px }
.warn { color: #e6a23c }
</style>
