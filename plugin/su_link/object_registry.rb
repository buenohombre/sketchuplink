module SketchupLink
  # In-memory index of the Ruby wrappers of the active model, keyed by object ID.
  # The model itself (groups + AttributeDictionary) is the source of truth: the registry
  # is rebuilt from it when a model is opened and after undo/redo.
  class ObjectRegistry
    OBJECT_TYPES = %w[Panel PanelContainer].freeze

    def initialize
      @objects = {}
      @drillings = {}
      @cutouts = {}
    end

    def cutouts
      @cutouts.values
    end

    def find_cutout(id)
      @cutouts[id]
    end

    def cutouts_for_panel(panel_id)
      @cutouts.values
              .select { |cutout| cutout.panel_id == panel_id }
              .sort_by { |cutout| [cutout.position, cutout.id] }
    end

    def set_panel_cutouts(panel_id, new_cutouts, model = Sketchup.active_model)
      old_ids = @cutouts.values.select { |c| c.panel_id == panel_id }.map(&:id)
      old_ids.each do |old_id|
        @cutouts.delete(old_id)
        Cutout.delete_from_model(model, old_id)
      end

      new_cutouts.each do |cutout|
        @cutouts[cutout.id] = cutout
        Cutout.save_to_model(model, cutout)
      end
    end

    def upsert_cutout(cutout, model = Sketchup.active_model)
      @cutouts[cutout.id] = cutout
      Cutout.save_to_model(model, cutout)
      cutout
    end

    def remove_cutouts_for_panel(panel_id, model = Sketchup.active_model)
      ids = @cutouts.values.select { |c| c.panel_id == panel_id }.map(&:id)
      ids.each do |cutout_id|
        @cutouts.delete(cutout_id)
        Cutout.delete_from_model(model, cutout_id)
      end
      ids
    end

    def drillings
      @drillings.values
    end

    def find_drilling(id)
      @drillings[id]
    end

    def drillings_for_panel(panel_id)
      @drillings.values
                .select { |drilling| drilling.panel_id == panel_id }
                .sort_by { |drilling| [drilling.position, drilling.id] }
    end

    def set_panel_drillings(panel_id, new_drillings, model = Sketchup.active_model)
      old_ids = @drillings.values.select { |d| d.panel_id == panel_id }.map(&:id)
      old_ids.each do |old_id|
        @drillings.delete(old_id)
        Drilling.delete_from_model(model, old_id)
      end

      new_drillings.each do |drilling|
        @drillings[drilling.id] = drilling
        Drilling.save_to_model(model, drilling)
      end
    end

    def upsert_drilling(drilling, model = Sketchup.active_model)
      @drillings[drilling.id] = drilling
      Drilling.save_to_model(model, drilling)
      drilling
    end

    def remove_drillings_for_panel(panel_id, model = Sketchup.active_model)
      ids = @drillings.values.select { |d| d.panel_id == panel_id }.map(&:id)
      ids.each do |drilling_id|
        @drillings.delete(drilling_id)
        Drilling.delete_from_model(model, drilling_id)
      end
      ids
    end

    # Every registered object (new, imported, restored by undo) is queued for sync;
    # SyncQueue skips objects whose data the server already has.
    def add(object)
      @objects[object.id] = object
      SyncQueue.changed(object.id)
      object
    end

    def ids
      @objects.keys
    end

    def list
      @objects.values.map(&:to_h)
    end

    def get(id)
      @objects.fetch(id) { raise ArgumentError, "Object not found: #{id}" }
    end

    def find(id)
      @objects[id]
    end

    def panel_containers
      @objects.values.grep(PanelContainer)
    end

    # Containers at the model root (they carry the project).
    def root_containers
      panel_containers.select { |container| container.container_id.nil? }
    end

    def find_by_entity_id(entity_id)
      @objects.values.find { |object| object.entity_id == entity_id }
    end

    def update(id, properties)
      object = get(id)
      object.update_properties(properties)
      SyncQueue.changed(id)
      object
    end

    # Deletes an object requested through the bridge: erases its group (a container with
    # all its content) and queues the deletion for the server.
    # notify: false replaces objects without deleting them from PostgreSQL (load_project).
    # start_operation: false runs inside an operation started by the caller.
    def delete(id, notify: true, start_operation: true)
      get(id)
      deleted = delete_object(id, start_operation: start_operation)
      SyncQueue.deleted(deleted) if notify
      { id: id, deleted: true }
    end

    def unregister(id)
      @objects.delete(id)
    end

    def clear
      deleted = []
      @objects.values.select { |object| object.container_id.nil? }.each do |object|
        deleted.concat(delete_object(object.id)) if @objects.key?(object.id)
      end
      SyncQueue.deleted(deleted)
      deleted.length
    end

    # The group was removed from the model by the user (Delete key, undo of creation, ...).
    # Forgets the object and, for a container, all its content without touching the model.
    # Returns the IDs of forgotten objects.
    def forget_entity(entity_id)
      object = find_by_entity_id(entity_id)
      return [] unless object

      forget_object(object)
    end

    # Rebuilds all Ruby objects from the groups of the model. Geometry is not recreated.
    def reload_from_model(model)
      @objects.clear
      @drillings.clear
      @cutouts.clear
      Drilling.load_all_from_model(model).each do |drilling|
        @drillings[drilling.id] = drilling
      end
      Cutout.load_all_from_model(model).each do |cutout|
        @cutouts[cutout.id] = cutout
      end
      SketchupLink.observe_entities(model.entities)
      model.entities.grep(Sketchup::Group).each do |group|
        import_entity(group, model.entities)
      end
    end

    # Registers the Ruby object for a group that carries SketchupLink attributes (for a
    # PanelContainer, also all its content). A copy of a group made by the user carries the
    # same attributes as the original, so it gets a new ID.
    def import_entity(group, parent_entities, parent: nil)
      return nil unless group.valid?
      return nil if group.get_attribute(DICT_NAME, 'markup') == true

      type = group.get_attribute(DICT_NAME, 'type')
      return nil unless OBJECT_TYPES.include?(type)

      id = group.get_attribute(DICT_NAME, 'id')
      existing = @objects[id] if id
      return existing if existing && existing.entity_id == group.entityID

      id_changed = false
      if id.nil? || (existing && existing.entity(group.model))
        id = "#{type == 'Panel' ? 'panel' : 'panel-container'}-#{SecureRandom.hex(8)}"
        write_attribute(group, 'id', id)
        id_changed = true
      end

      sync_copied_panel_face_ids(group, id) if id_changed && type == 'Panel'

      parent ||= container_for(parent_entities)
      container_id = parent&.id
      write_attribute(group, 'container_id', container_id) if group.get_attribute(DICT_NAME, 'container_id') != container_id

      object = if type == 'PanelContainer'
                 import_container(group, id, container_id)
               else
                 import_panel(group, id, container_id)
               end
      return nil unless object

      if parent
        object.is_a?(Panel) ? parent.register_panel(object) : parent.register_container(object)
      end
      object
    end

    private

    # The PanelContainer whose SketchUp group owns these entities, or nil for the model root.
    def container_for(entities)
      definition = entities.parent
      return nil unless definition.is_a?(Sketchup::ComponentDefinition)

      panel_containers.find do |container|
        group = container.entity(entities.model)
        group && group.definition == definition
      end
    end

    def import_container(group, id, container_id)
      container = add(PanelContainer.from_entity(group, id: id, container_id: container_id))
      SketchupLink.observe_entities(group.entities)
      group.entities.grep(Sketchup::Group).each do |child|
        import_entity(child, group.entities, parent: container)
      end
      container
    end

    def import_panel(group, id, container_id)
      panel = Panel.from_entity(group, id: id, container_id: container_id)
      panel ? add(panel) : nil
    end

    # Fixes attributes of copied or moved groups. The change is merged into the previous
    # undo step (transparent operation), so it does not appear as a separate Undo item.
    def write_attribute(group, key, value)
      model = group.model
      model.start_operation('SketchUp Link: sync attributes', true, false, true)
      if value.nil?
        group.delete_attribute(DICT_NAME, key)
      else
        group.set_attribute(DICT_NAME, key, value)
      end
      model.commit_operation
    end

    # When a Panel group is copied in SketchUp, its faces still carry the source panel's
    # face IDs ("<old_panel_id>:face:<1..6>"). Retags them to the new panel ID.
    def sync_copied_panel_face_ids(group, panel_id)
      faces = group.entities.grep(Sketchup::Face).select do |su_face|
        su_face.valid? && su_face.get_attribute(DICT_NAME, 'face_number')
      end
      return if faces.empty?

      model = group.model
      model.start_operation('SketchUp Link: sync face IDs', true, false, true)
      faces.each do |su_face|
        num = su_face.get_attribute(DICT_NAME, 'face_number')
        su_face.set_attribute(DICT_NAME, 'id', "#{panel_id}:face:#{num}")
      end
      model.commit_operation
    end

    # Removes the object (and the content of a container) from the registry and from its
    # parent. Returns the removed IDs.
    def forget_object(object)
      ids = [object.id]
      ids.concat(object.descendants.map(&:id)) if object.is_a?(PanelContainer)
      ids.each do |id|
        @objects.delete(id)
        @drillings.delete_if { |_drilling_id, drilling| drilling.panel_id == id }
        @cutouts.delete_if { |_cutout_id, cutout| cutout.panel_id == id }
      end
      object.parent_container&.remove_child(object.id)
      ids
    end

    # Erases the object's group (with all content of a container) and forgets the objects.
    # Returns the IDs of deleted objects.
    def delete_object(id, start_operation: true)
      object = @objects[id]
      return [] unless object

      model = Sketchup.active_model
      ids = forget_object(object)
      ids.each do |panel_id|
        remove_drillings_for_panel(panel_id, model)
        remove_cutouts_for_panel(panel_id, model)
      end
      object.erase(start_operation: start_operation)
      ids
    end
  end
end
