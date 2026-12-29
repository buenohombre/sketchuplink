module SketchupLink
  # Attribute dictionary on SketchUp groups. It is the persistent storage of the plugin
  # inside the .skp file: Ruby objects are rebuilt from it when a model is opened and
  # after undo/redo.
  DICT_NAME = 'SketchupLink'.freeze

  # Base of the Ruby wrappers (Data Mapper) of SketchUp groups: Panel and PanelContainer.
  # Every object lives either at the model root or inside a PanelContainer
  # (container_id); its placement is the group transformation relative to that parent.
  class BaseObject
    attr_reader :id, :entity_id, :container_id

    def initialize(id:, container_id: nil)
      @id = id
      @entity_id = nil
      @container_id = container_id
    end

    def object_type
      raise NotImplementedError
    end

    # The SketchUp group that represents this object, or nil when it was deleted.
    def entity(model = Sketchup.active_model)
      return nil unless @entity_id

      entity = model.find_entity_by_id(@entity_id)
      entity if entity && entity.valid?
    end

    def bind_entity(group)
      @entity_id = group.entityID
    end

    # The PanelContainer that contains this object, or nil at the model root.
    def parent_container
      return nil unless @container_id

      parent = SketchupLink.object_registry.find(@container_id)
      parent if parent.is_a?(PanelContainer)
    end

    # Containers from the outermost one down to the direct parent.
    def ancestors
      chain = []
      current = parent_container
      while current && !chain.include?(current)
        chain.unshift(current)
        current = current.parent_container
      end
      chain
    end

    # Placement of the object in model coordinates (through all parent containers).
    def world_transformation(model = Sketchup.active_model)
      group = entity(model)
      local = group ? group.transformation : Geom::Transformation.new
      parent_world_transformation(model) * local
    end

    # Placement of the parent container in model coordinates (identity at the root).
    def parent_world_transformation(model = Sketchup.active_model)
      parent = parent_container
      parent ? parent.world_transformation(model) : Geom::Transformation.new
    end

    def save_attributes(group)
      group.set_attribute(DICT_NAME, 'id', @id)
      group.set_attribute(DICT_NAME, 'type', object_type)
      if @container_id
        group.set_attribute(DICT_NAME, 'container_id', @container_id)
      else
        group.delete_attribute(DICT_NAME, 'container_id')
      end
    end

    def to_h
      {
        id: @id,
        object_type: object_type,
        entity_id: @entity_id,
        container_id: @container_id
      }
    end

    def erase
      raise NotImplementedError
    end

    def update_properties(properties)
      raise NotImplementedError
    end

    def placement_state
      { entity_id: @entity_id, container_id: @container_id }
    end

    def restore_placement_state(state)
      @entity_id = state.fetch(:entity_id)
      @container_id = state.fetch(:container_id)
    end

    protected

    # Forgets the entity before erasing it, so the EntitiesObserver does not treat our own
    # deletion as a user action.
    def erase_entity(model)
      existing = entity(model)
      EditContext.exit_if_inside(model, existing) if existing
      @entity_id = nil
      existing.erase! if existing
    end

    # Entities collection that holds the object's group: the parent container's group or
    # the model root.
    def parent_entities(model = Sketchup.active_model)
      parent = parent_container
      group = parent&.entity(model)
      group ? group.entities : model.entities
    end

    # Raises unless target is a PanelContainer present in the model and not this object
    # or one of its descendants.
    def validate_target_container!(target, model)
      raise ArgumentError, 'Expected a PanelContainer.' unless target.is_a?(PanelContainer)
      raise ArgumentError, "PanelContainer not found: #{target.id}" unless target.entity(model)
      if target.equal?(self) || target.ancestors.include?(self)
        raise ArgumentError, 'A PanelContainer cannot be moved into itself or into its own content.'
      end
    end
  end
end
