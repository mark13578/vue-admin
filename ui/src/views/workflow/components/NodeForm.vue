<template>
  <el-form label-width="96px" label-position="left" size="default">
    <el-form-item label="名稱"><el-input v-model="node.name" maxlength="60" @input="$emit('rename', node)" /></el-form-item>
    <template v-if="node.type === 'approval'">
      <el-form-item label="簽核人">
        <ApproverEditor v-model="node.approvers" />
      </el-form-item>
      <el-form-item label="簽核方式">
        <el-select v-model="node.mode" style="width: 260px">
          <el-option v-for="m in MODE_OPTIONS" :key="m.value" :label="m.label" :value="m.value" />
        </el-select>
        <span v-if="node.mode === 'ratio'" style="margin-left: 10px">達 <el-input-number v-model="node.ratio" :min="1" :max="100" controls-position="right" style="width: 110px" /> % 同意</span>
        <div class="hint">只有一位簽核人時，三種方式沒有差別。</div>
      </el-form-item>
      <el-form-item label="簽核人就是起單人">
        <el-select v-model="node.selfRule" style="width: 260px">
          <el-option v-for="m in SELF_OPTIONS" :key="m.value" :label="m.label" :value="m.value" />
        </el-select>
        <div class="hint">例如主管自己起單：略過這關、改由上一級簽，或自己簽（用在「回簽給起單人」）。</div>
      </el-form-item>
      <el-form-item label="逾時提醒">
        <el-input-number v-model="node.timeoutHours" :min="0" :max="8760" controls-position="right" /> 小時
        <div class="hint">0 = 不提醒。逾時會發出「簽核：待辦逾時」通知事件。</div>
      </el-form-item>
      <el-form-item v-if="node.timeoutHours > 0" label="逾時自動處理">
        <el-select v-model="node.timeoutAction" style="width: 100%">
          <el-option label="只通知（預設）" value="notify" /><el-option label="自動同意" value="approve" /><el-option label="自動退回起單人" value="returnInitiator" />
          <el-option label="自動否決" value="reject" /><el-option label="轉給上級主管" value="escalate" />
        </el-select>
        <div class="hint">逾時通知之後再執行。自動同意不會檢查欄位必填；轉給上級主管 = 簽核人所屬部門往上第一位可用的主管（簽核人本人不算）。</div>
      </el-form-item>
      <el-form-item label="表單欄位權限"><FieldPerms :node="node" /></el-form-item>
    </template>
    <div v-else-if="node.type === 'exclusive'" class="hint">條件分支：到連線上設定條件，由上而下第一條符合的往下走；沒有符合時走標為「其他情況」的那條。</div>
    <div v-else-if="node.type === 'parallelSplit'" class="hint">並簽分流：所有出線同時進行。</div>
    <div v-else-if="node.type === 'parallelJoin'" class="hint">並簽匯合：等所有進線都完成才往下。</div>
  </el-form>
</template>

<script setup>
import ApproverEditor from './ApproverEditor.vue'
import FieldPerms from './FieldPerms.vue'
import { MODE_OPTIONS, SELF_OPTIONS } from './graphModel'
defineProps({ node: { type: Object, required: true } })
defineEmits(['rename'])
</script>

<style scoped>
.hint { color: #909399; font-size: 12px; line-height: 1.5; width: 100% }
</style>
